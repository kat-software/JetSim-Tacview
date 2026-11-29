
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
    public required Vehicle[] Vehicles { get; init; }
    public required Frame[] Frames { get; init; }
    public required Bullet[] Bullets { get; init; }
    public required Hit[] Hits { get; init; }
    public required VehicleEvent[] Events { get; init; }
    public WeaponTrack[] Weapons { get; init; } = [];
    /// <summary>Guided weapons' samples, in time order.</summary>
    public WeaponSample[] WeaponSamples { get; init; } = [];

    public enum WeaponKind
    {
        Guided = 0, // Sampled as it flies.
        Bomb = 1, // Falls with gravity and drag from its release.
    }

    /// <summary>A missile's or bomb's flight. Launcher is a vehicle index or -1. The release fields are a bomb's.</summary>
    public sealed record WeaponTrack(WeaponKind Kind, string Name, int Launcher, float Start, float End, bool Exploded, Vector3 EndPosition,
        float ReleaseTime, Vector3 ReleasePosition, Vector3 ReleaseVelocity, float Drag, float FixedStep);

    public sealed record WeaponSample(float Time, int Track, Vector3 Position, Quaternion Rotation);

    public sealed record Vehicle(string Name, string ObjectType, string Color, string Callsign, string Pilot);

    /// <summary>Unity world space, with the floating origin offset already removed by the recorder.</summary>
    public sealed record VehicleState(Vector3 Position, Quaternion Rotation, float TrueAirSpeed);

    public sealed record Frame(float Time, VehicleState[] States);

    /// <summary>A bullet's position and velocity at SampleTime. It flies a straight line plus gravity from there.</summary>
    public sealed record Bullet(float SampleTime, float SpawnTime, float DeathTime, uint Id, Vector3 Position, Vector3 Velocity, float GravityScale);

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
    }

    /// <param name="Other">The killer's vehicle index for Destroyed, otherwise -1.</param>
    /// <param name="Text">The new pilot for Pilot, the killer's pilot for Destroyed.</param>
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
        var tokens = new TokenReader(payload);

        tokens.Expect("JSTV");
        int version = tokens.Int();
        if (version is < 2 or > 5) throw new FormatException($"Unsupported export version {version}. This converter reads versions 2 to 5.");

        tokens.Expect("REF");
        double latitude = tokens.Double();
        double longitude = tokens.Double();
        double seaLevel = tokens.Double();
        DateTime start = DateTime.Parse(tokens.Next(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var gravity = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());

        tokens.Expect("OBJ");
        var vehicles = new Vehicle[tokens.Int()];
        for (int i = 0; i < vehicles.Length; i++)
            vehicles[i] = new Vehicle(tokens.Text(), tokens.Text(), tokens.Text(), tokens.Text(), tokens.Text());

        tokens.Expect("FRAMES");
        var frames = new Frame[tokens.Int()];
        for (int f = 0; f < frames.Length; f++)
        {
            float time = tokens.Float();
            var states = new VehicleState[vehicles.Length];
            for (int v = 0; v < states.Length; v++)
            {
                var position = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
                var rotation = new Quaternion(tokens.Float(), tokens.Float(), tokens.Float(), tokens.Float());
                states[v] = new VehicleState(position, rotation, tokens.Float());
            }
            frames[f] = new Frame(time, states);
        }

        tokens.Expect("SPAWNS");
        var bullets = new Bullet[tokens.Int()];
        for (int i = 0; i < bullets.Length; i++)
        {
            float sampleTime = tokens.Float();
            float spawnTime = tokens.Float();
            float deathTime = tokens.Float();
            uint id = uint.Parse(tokens.Next(), CultureInfo.InvariantCulture);
            var position = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
            var velocity = new Vector3(tokens.Float(), tokens.Float(), tokens.Float());
            bullets[i] = new Bullet(sampleTime, spawnTime, deathTime, id, position, velocity, tokens.Float());
        }

        tokens.Expect("HITS");
        var hits = new Hit[tokens.Int()];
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
            events = new VehicleEvent[tokens.Int()];
            for (int i = 0; i < events.Length; i++)
                events[i] = new VehicleEvent(tokens.Float(), (EventKind)tokens.Int(), tokens.Int(), tokens.Int(), tokens.Text());
        }

        // Version 5 added missiles and bombs.
        var weapons = Array.Empty<WeaponTrack>();
        var weaponSamples = Array.Empty<WeaponSample>();
        if (version >= 5)
        {
            tokens.Expect("WEAPONS");
            weapons = new WeaponTrack[tokens.Int()];
            for (int i = 0; i < weapons.Length; i++)
                weapons[i] = new WeaponTrack((WeaponKind)tokens.Int(), tokens.Text(), tokens.Int(), tokens.Float(), tokens.Float(), tokens.Int() != 0,
                    new Vector3(tokens.Float(), tokens.Float(), tokens.Float()), tokens.Float(),
                    new Vector3(tokens.Float(), tokens.Float(), tokens.Float()), new Vector3(tokens.Float(), tokens.Float(), tokens.Float()),
                    tokens.Float(), tokens.Float());

            tokens.Expect("WSAMPLES");
            weaponSamples = new WeaponSample[tokens.Int()];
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

        public int Int() => int.Parse(Next(), CultureInfo.InvariantCulture);
        public float Float() => float.Parse(Next(), CultureInfo.InvariantCulture);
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
