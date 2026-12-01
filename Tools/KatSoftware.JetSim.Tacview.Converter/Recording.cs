
using System.Globalization;
using System.Numerics;

namespace KatSoftware.JetSim.Tacview.Converter;

public sealed class Recording
{
    public required double ReferenceLatitude { get; init; }
    public required double ReferenceLongitude { get; init; }
    public required double SeaLevel { get; init; }
    public required DateTime StartUtc { get; init; }
    public required Vector3 Gravity { get; init; }
    /// <summary>The display name of the player who recorded it, when the format has it. Empty otherwise.</summary>
    public string RecordedBy { get; init; } = "";
    /// <summary>The world's own title and comments, for Tacview. Only a text export has them.</summary>
    public string Title { get; init; } = "";
    public string Comments { get; init; } = "";
    /// <summary>Where the data comes from, which decides how exact it is.</summary>
    public Quality Source { get; init; } = Quality.Full;
    public required Vehicle[] Vehicles { get; init; }
    public required Frame[] Frames { get; init; }
    public required Bullet[] Bullets { get; init; }
    public required Hit[] Hits { get; init; }
    public required VehicleEvent[] Events { get; init; }
    public WeaponTrack[] Weapons { get; init; } = [];
    /// <summary>Guided weapons' samples, in time order.</summary>
    public WeaponSample[] WeaponSamples { get; init; } = [];

    public enum Quality
    {
        Full, // A text export: everything that was recorded.
        Compact, // Thinned and rounded, with every recorded bullet.
        CompactBursts, // Thinned and rounded, with bullets made up from when each gun fired.
    }

    /// <summary>What a state's telemetry holds, by index. NaN where the recorder doesn't know it.</summary>
    public static class TelemetryIndex
    {
        public const int VerticalG = 0, Throttle = 1, Agl = 2; // Recorded on every frame, Agl only in versions 6 and 7.
        public const int Afterburner = 3, LandingGear = 4, Flaps = 5, AirBrakes = 6, Tailhook = 7, OnGround = 8, Health = 9, Fuel = 10; // Recorded on change. Fuel is a fraction of a full tank.
        public const int FuelWeight = 11; // In kg. Only version 6 exports have it; later ones have the fraction and what a full tank weighs.
        public const int Count = 12;
    }

    public enum WeaponKind
    {
        Guided = 0, // Sampled as it flies.
        Bomb = 1, // Falls with gravity and drag from its release.
        GuidedGroundAttack = 2, // Sampled as it flies too. Only the table shows them differently.
    }

    /// <summary>A missile's or bomb's flight. Launcher is a vehicle index or -1. The release fields are a bomb's.</summary>
    public sealed record WeaponTrack(WeaponKind Kind, string Name, int Launcher, float Start, float End, bool Exploded, Vector3 EndPosition,
        float ReleaseTime, Vector3 ReleasePosition, Vector3 ReleaseVelocity, float Drag, float FixedStep);

    public sealed record WeaponSample(float Time, int Track, Vector3 Position, Quaternion Rotation);

    /// <param name="Centre">The recorded point from the model's pivot, in metres along the vehicle's axes. Zero before it was recorded.</param>
    public sealed record Vehicle(string Name, string ObjectType, string Color, string Callsign, string Pilot,
        string Registration = "", string Group = "", string Coalition = "", string Country = "", float FullFuelKilograms = 0f, Vector3 Centre = default);

    /// <summary>Unity world space, with the floating origin offset already removed by the recorder.</summary>
    /// <param name="Telemetry">By TelemetryIndex, or null when the recording has none.</param>
    public sealed record VehicleState(Vector3 Position, Quaternion Rotation, float TrueAirSpeed, float[]? Telemetry = null);

    public sealed record Frame(float Time, VehicleState[] States);

    /// <summary>A bullet's position and velocity at SampleTime. It flies a straight line plus gravity from there.</summary>
    /// <param name="Vehicle">The vehicle that fired it, or -1.</param>
    /// <param name="Gun">Which gun fired it, counted across the recording, or -1 when the recording doesn't say.</param>
    public sealed record Bullet(float SampleTime, float SpawnTime, float DeathTime, uint Id, Vector3 Position, Vector3 Velocity, float GravityScale,
        int Vehicle = -1, int Gun = -1);

    /// <summary>A bullet hit something here. Radius is how far off the point can be.</summary>
    public sealed record Hit(float Time, Vector3 Position, float Radius);

    public enum EventKind
    {
        Pilot = 0,
        Destroyed = 1,
        TakeOff = 2,
        Landing = 3,
        Left = 4, // The vehicle's object turned off.
        Returned = 5,
        Respawned = 6, // Back after being destroyed.
        Flares = 7,
        Chaff = 8,
        Hit = 9, // A weapon did damage to it.
    }

    /// <param name="Other">The killer's vehicle index for Destroyed, the attacker's for Hit, how many for Flares and Chaff, otherwise -1.</param>
    /// <param name="Text">The new pilot for Pilot, or empty when they left, the killer's pilot for Destroyed.</param>
    public sealed record VehicleEvent(float Time, EventKind Kind, int Vehicle, int Other, string Text);

    /// <summary>
    /// Reads a recording from the log: the text export, or a compact recording (a shared or saved one) as base64 after
    /// <c>JSTVC &lt;version&gt;</c>, split over the chunks' tokens.
    /// </summary>
    public static Recording FromLog(string payload) => CompactFromLog(payload) is byte[] data ? Compact.Decode(data) : Parse(payload);

    /// <summary>The file extension for the compact format, which the world loads from a URL as it is.</summary>
    public const string CompactExtension = ".jstc";

    /// <summary>A compact export's bytes, or null for a text export.</summary>
    public static byte[]? CompactFromLog(string payload)
    {
        if (!payload.StartsWith("JSTVC ")) return null;
        string[] tokens = payload.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return System.Convert.FromBase64String(string.Concat(tokens.Skip(2)));
    }

    /// <summary>Parses the token stream TV_Recorder writes. See the EXPORT region there for the layout.</summary>
    public static Recording Parse(string payload)
    {
        try
        {
            return ParseTokens(payload);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or DivideByZeroException or OutOfMemoryException)
        {
            throw new FormatException($"The recording is damaged: {e.Message}", e);
        }
    }

    static Recording ParseTokens(string payload)
    {
        var tokens = new TokenReader(payload);

        tokens.Expect("JSTV");
        int version = tokens.Int();
        if (version is < 2 or > 9) throw new FormatException($"Unsupported export version {version}. This converter reads versions 2 to 9.");

        tokens.Expect("REF");
        double latitude = tokens.Double();
        double longitude = tokens.Double();
        double seaLevel = tokens.Double();
        DateTime start = DateTime.Parse(tokens.Next(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var gravity = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
        // Version 6 added who recorded it and the world's title and comments.
        string recordedBy = version >= 6 ? tokens.Text() : "", title = version >= 6 ? tokens.Text() : "", comments = version >= 6 ? tokens.Text() : "";

        tokens.Expect("OBJ");
        var vehicles = new Vehicle[tokens.Count()];
        for (int i = 0; i < vehicles.Length; i++)
        {
            vehicles[i] = new Vehicle(tokens.Text(), tokens.Text(), tokens.Text(), tokens.Text(), tokens.Text());
            if (version >= 6)
                vehicles[i] = vehicles[i] with { Registration = tokens.Text(), Group = tokens.Text(), Coalition = tokens.Text(), Country = tokens.Text() };
            // Version 7 has fuel as a fraction, so it says what a full tank weighs.
            if (version >= 7) vehicles[i] = vehicles[i] with { FullFuelKilograms = tokens.Float() };
            if (version >= 9) vehicles[i] = vehicles[i] with { Centre = new Vector3(tokens.Float(), tokens.Float(), tokens.Float()) };
        }

        tokens.Expect("FRAMES");
        var frames = new Frame[tokens.Count()];
        for (int f = 0; f < frames.Length; f++)
        {
            float time = tokens.Float();
            var states = new VehicleState[vehicles.Length];
            for (int v = 0; v < states.Length; v++)
            {
                var position = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
                var rotation = new Quaternion(tokens.Float(), tokens.Float(), tokens.Float(), tokens.Float());
                if (!float.IsFinite(position.LengthSquared()) || !float.IsFinite(rotation.LengthSquared())) throw new FormatException($"Vehicle {v} is nowhere in frame {f}.");
                float speed = tokens.Float();
                float[]? telemetry = null;
                if (version >= 6)
                {
                    telemetry = new float[TelemetryIndex.Count];
                    Array.Fill(telemetry, float.NaN);
                    // Versions 6 and 7 had the height above ground too.
                    for (int i = 0; i <= (version >= 8 ? TelemetryIndex.Throttle : TelemetryIndex.Agl); i++) telemetry[i] = tokens.FloatOrNaN();
                }
                states[v] = new VehicleState(position, rotation, speed, telemetry);
            }
            frames[f] = new Frame(time, states);
        }

        // Version 6: what changes now and then, as changes. Each holds from its frame on.
        if (version >= 6)
        {
            tokens.Expect("CHANGES");
            int changes = tokens.Count();
            var last = new float[vehicles.Length * TelemetryIndex.Count];
            Array.Fill(last, float.NaN);
            int filled = 0; // Frames whose values are final.
            void FillTo(int frame)
            {
                for (; filled < frame; filled++)
                    for (int v = 0; v < vehicles.Length; v++)
                        Array.Copy(last, v * TelemetryIndex.Count + TelemetryIndex.Agl + 1, frames[filled].States[v].Telemetry!, TelemetryIndex.Agl + 1, TelemetryIndex.Count - TelemetryIndex.Agl - 1);
            }
            for (int i = 0; i < changes; i++)
            {
                int frame = tokens.Int(), vehicle = tokens.Int(), index = tokens.Int();
                float value = tokens.FloatOrNaN();
                if (frame < filled || frame >= frames.Length || vehicle < 0 || vehicle >= vehicles.Length || index <= TelemetryIndex.Agl || index > TelemetryIndex.Fuel)
                    throw new FormatException($"A change that doesn't fit the recording: frame {frame}, vehicle {vehicle}, property {index}.");
                FillTo(frame);
                if (version == 6 && index == TelemetryIndex.Fuel) index = TelemetryIndex.FuelWeight;
                last[vehicle * TelemetryIndex.Count + index] = value;
            }
            FillTo(frames.Length);
        }

        tokens.Expect("SPAWNS");
        var bullets = new Bullet[tokens.Count()];
        for (int i = 0; i < bullets.Length; i++)
        {
            float sampleTime = tokens.Float();
            float spawnTime = tokens.Float();
            float deathTime = tokens.Float();
            uint id = uint.Parse(tokens.Next(), CultureInfo.InvariantCulture);
            var position = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
            var velocity = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
            bullets[i] = new Bullet(sampleTime, spawnTime, deathTime, id, position, velocity, tokens.Float());
            if (version >= 6) bullets[i] = bullets[i] with { Vehicle = tokens.Int(), Gun = tokens.Int() };
        }

        tokens.Expect("HITS");
        var hits = new Hit[tokens.Count()];
        for (int i = 0; i < hits.Length; i++)
        {
            float time = tokens.Float();
            var position = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
            hits[i] = new Hit(time, position, tokens.Float());
        }

        // Version 3 added vehicle events.
        var events = Array.Empty<VehicleEvent>();
        if (version >= 3)
        {
            tokens.Expect("EVENTS");
            events = new VehicleEvent[tokens.Count()];
            for (int i = 0; i < events.Length; i++)
                events[i] = new VehicleEvent(tokens.Float(), (EventKind)tokens.Int(), tokens.Int(), tokens.Int(), tokens.Text());
        }

        // Version 5 added missiles and bombs.
        var weapons = Array.Empty<WeaponTrack>();
        var weaponSamples = Array.Empty<WeaponSample>();
        if (version >= 5)
        {
            tokens.Expect("WEAPONS");
            weapons = new WeaponTrack[tokens.Count()];
            for (int i = 0; i < weapons.Length; i++)
                weapons[i] = new WeaponTrack((WeaponKind)tokens.Int(), tokens.Text(), tokens.Int(), tokens.Float(), tokens.Float(), tokens.Int() != 0,
                    new Vector3(tokens.Float(), tokens.Float(), tokens.Float()), tokens.Float(),
                    new Vector3(tokens.Float(), tokens.Float(), tokens.Float()), new Vector3(tokens.Float(), tokens.Float(), tokens.Float()),
                    tokens.Float(), tokens.Float());

            tokens.Expect("WSAMPLES");
            weaponSamples = new WeaponSample[tokens.Count()];
            for (int i = 0; i < weaponSamples.Length; i++)
                weaponSamples[i] = new WeaponSample(tokens.Float(), tokens.Int(), new Vector3(tokens.Float(), tokens.Float(), tokens.Float()),
                    new Quaternion(tokens.Float(), tokens.Float(), tokens.Float(), tokens.Float()));
        }

        // Version 4 can end with the part to keep, from the preview's trim handles.
        float trimStart = 0f, trimEnd = float.PositiveInfinity;
        bool trimmed = false;
        if (version >= 4 && tokens.Peek() == "TRIM")
        {
            tokens.Expect("TRIM");
            trimStart = tokens.Float();
            trimEnd = tokens.Float();
            trimmed = true;
        }

        tokens.Expect("END");

        var recording = new Recording
        {
            ReferenceLatitude = latitude,
            ReferenceLongitude = longitude,
            SeaLevel = seaLevel,
            StartUtc = start,
            Gravity = gravity,
            RecordedBy = recordedBy,
            Title = title,
            Comments = comments,
            Vehicles = vehicles,
            Frames = frames,
            Bullets = bullets,
            Hits = hits,
            Events = events,
            Weapons = weapons,
            WeaponSamples = weaponSamples,
        };
        return trimmed ? recording.Trimmed(trimStart, trimEnd) : recording;
    }

    private sealed class TokenReader(string payload)
    {
        private readonly string[] _tokens = payload.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        private int _index;

        public string Next()
        {
            if (_index == _tokens.Length) throw new FormatException("The export ended early.");
            return _tokens[_index++];
        }

        public string? Peek() => _index < _tokens.Length ? _tokens[_index] : null;

        public void Expect(string marker)
        {
            string token = Next();
            if (token != marker) throw new FormatException($"Expected {marker} but found {token} at token {_index - 1}.");
        }

        /// <summary>How many of something follow, which takes at least a token each.</summary>
        public int Count()
        {
            int count = Int();
            if (count < 0 || count > _tokens.Length - _index) throw new FormatException($"A count of {count} with {_tokens.Length - _index} tokens left.");
            return count;
        }

        public int Int() => int.Parse(Next(), CultureInfo.InvariantCulture);
        public float Float() => float.Parse(Next(), CultureInfo.InvariantCulture);
        /// <summary>A number, or NaN for the - that stands in for one the recorder doesn't know.</summary>
        public float FloatOrNaN() => Next() is var token && token == "-" ? float.NaN : float.Parse(token, CultureInfo.InvariantCulture);
        public double Double() => double.Parse(Next(), CultureInfo.InvariantCulture);

        /// <summary>Undoes TV_Utils.EscapeToken.</summary>
        public string Text()
        {
            string token = Next();
            if (token == "%00") return "";
            return token.Replace("%20", " ").Replace("%0A", "\n").Replace("%0D", "\r").Replace("%25", "%");
        }
    }
}
