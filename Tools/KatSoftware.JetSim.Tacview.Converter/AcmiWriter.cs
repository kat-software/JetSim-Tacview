
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>Turns a recording into ACMI 2.2 text. https://raia-software-inc.gitbook.io/tacview/technical-documentation/acmi-telemetry-file-format</summary>
public static class AcmiWriter
{
    /// <summary>Bullet ids start above 32 bits so they can't collide with the vehicle ids, which count up from 1.</summary>
    private const ulong _BULLET_ID_OFFSET = 0x100000000UL;

    /// <summary>Explosion ids start above the bullet ids.</summary>
    private const ulong _EXPLOSION_ID_OFFSET = 0x200000000UL;

    /// <summary>Weapon ids start above the explosion ids, and their explosions above those.</summary>
    private const ulong _WEAPON_ID_OFFSET = 0x300000000UL;
    private const ulong _WEAPON_EXPLOSION_ID_OFFSET = 0x400000000UL;

    /// <summary>Flare and chaff ids start above those.</summary>
    private const ulong _DECOY_ID_OFFSET = 0x500000000UL;

    /// <summary>How often a falling bomb, flare or chaff bundle gets a new position. Tacview fills in between.</summary>
    private const float _BOMB_STEP = 0.25f;
    private const float _WEAPON_EXPLOSION_RADIUS = 15f;
    private const float _WEAPON_EXPLOSION_SECONDS = 1f;

    /// <summary>How often a fading plane or a growing explosion gets a new Visible and Radius.</summary>
    private const float _EFFECT_STEP = 0.05f;
    private const float _HOLD_GAP = 0.01f;

    /// <summary>The Pilot of an aircraft nobody is in.</summary>
    public const string Unoccupied = "Unoccupied";

    /// <summary>Hits by the same attacker closer together than this get one message.</summary>
    private const float _HIT_MESSAGE_GAP = 3f;

    /// <summary>A gun's shots further apart than this are separate bursts, for the trigger.</summary>
    private const float _BURST_GAP = 1f;

    /// <summary>ACMI's name and number format for each kind of telemetry, by TelemetryIndex.</summary>
    private static readonly (string Name, string Format)[] _telemetry =
    [
        ("VerticalGForce", "0.##"), ("Throttle", "0.###"), ("Afterburner", "0.##"), ("LandingGear", "0.##"), ("Flaps", "0.##"),
        ("AirBrakes", "0.##"), ("Tailhook", "0.##"), ("OnGround", "0"), ("Health", "0.###"), ("FuelWeight", "0.#"), // ACMI has no fuel fraction, only weights.
    ];

    public static string FileName(Recording recording) =>
        $"VRChat-{recording.StartUtc.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'", CultureInfo.InvariantCulture)}.zip.acmi";

    /// <summary>The zipped ACMI file Tacview opens. The entry inside is named data.acmi.</summary>
    public static byte[] WriteZip(Recording recording)
    {
        using var file = new MemoryStream();
        WriteZip(recording, file);
        return file.ToArray();
    }

    private static void WriteZip(Recording recording, Stream file)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
        ZipArchiveEntry entry = zip.CreateEntry("data.acmi", CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(Write(recording));
    }

    public static string Write(Recording recording)
    {
        var acmi = new StringBuilder();
        var projection = new FlatWorldProjection(recording.ReferenceLatitude, recording.SeaLevel);
        // Sub-seconds only when there are any, so a whole second stays in the plain form.
        string start = recording.StartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", CultureInfo.InvariantCulture);

        acmi.Append("FileType=text/acmi/tacview\n");
        acmi.Append("FileVersion=2.2\n");
        acmi.Append("0,DataSource=VRChat\n");
        if (recording.RecordedBy != "") acmi.Append("0,Author=").Append(Escape(recording.RecordedBy)).Append('\n');
        acmi.Append("0,DataRecorder=JetSim Tacview\n");
        if (recording.Title != "") acmi.Append("0,Title=").Append(Escape(recording.Title)).Append('\n');
        string quality = recording.Source switch
        {
            Recording.Quality.Compact => "Compact recording: positions within about 3 m and rotations within about 2.5 degrees.",
            Recording.Quality.CompactBursts => "Compact recording: positions within about 3 m and rotations within about 2.5 degrees. Bullets are made up from when each gun fired.",
            _ => "Full recording: every recorded frame, bullet and hit.",
        };
        acmi.Append("0,Comments=").Append(Escape(recording.Comments == "" ? quality : recording.Comments + " " + quality)).Append('\n');
        acmi.Append("0,ReferenceTime=").Append(start).Append('\n');
        acmi.Append("0,RecordingTime=").Append(start).Append('\n');
        acmi.Append("0,ReferenceLongitude=").Append(Format(recording.ReferenceLongitude, "0.##########")).Append('\n');
        acmi.Append("0,ReferenceLatitude=").Append(Format(recording.ReferenceLatitude, "0.##########")).Append('\n');

        // Vehicles and bullets are written at different times, so collect the lines first and sort them.
        var lines = new List<TimedLine>();

        // A vehicle whose object is turned off isn't written, and leaves Tacview until it turns back on.
        Recording.VehicleEvent[] presence = recording.Events
            .Where(e => e.Kind is Recording.EventKind.Left or Recording.EventKind.Returned)
            .OrderBy(e => e.Time)
            .ToArray();
        var present = new bool[recording.Vehicles.Length];
        var written = new bool[recording.Vehicles.Length]; // Whether Tacview has the vehicle right now.
        // What Tacview last got for each vehicle, so a line only has what changed. A frame where nothing changed gets no
        // line, and the last such frame is written once the vehicle changes again, so Tacview doesn't interpolate across
        // the still stretch.
        var lastParts = new string[recording.Vehicles.Length][];
        var lastSpeed = new string[recording.Vehicles.Length];
        var lastTelemetry = new string[recording.Vehicles.Length][];
        var stillTime = new double[recording.Vehicles.Length];
        var still = new bool[recording.Vehicles.Length];
        int presenceIndex = 0;
        Array.Fill(present, true);

        for (int f = 0; f < recording.Frames.Length; f++)
        {
            Recording.Frame frame = recording.Frames[f];

            // The recorder adds these events in the same capture as the frame, so an event at the frame's time applies to it.
            while (presenceIndex < presence.Length && presence[presenceIndex].Time <= frame.Time)
            {
                Recording.VehicleEvent change = presence[presenceIndex++];
                if (change.Vehicle >= 0 && change.Vehicle < present.Length) present[change.Vehicle] = change.Kind == Recording.EventKind.Returned;
            }

            for (int v = 0; v < frame.States.Length; v++)
            {
                if (!present[v])
                {
                    if (written[v])
                    {
                        string leftId = Id((ulong)v + 1);
                        lines.Add(new TimedLine(frame.Time, 0, "0,Event=LeftArea|" + leftId + "|"));
                        lines.Add(new TimedLine(frame.Time, 1, "-" + leftId));
                        written[v] = false;
                        still[v] = false;
                    }
                    continue;
                }

                Recording.VehicleState state = frame.States[v];
                string[] parts = projection.VehicleTransform(state.Position, state.Rotation).Split('|');
                string speed = Format(state.TrueAirSpeed, "0.##");
                string[] telemetry = TelemetryTexts(state, recording.Vehicles[v]);
                var line = new StringBuilder();
                line.Append(Id((ulong)v + 1));

                if (written[v])
                {
                    bool changed = speed != lastSpeed[v] || !telemetry.SequenceEqual(lastTelemetry[v]);
                    for (int i = 0; i < parts.Length && !changed; i++) changed = parts[i] != lastParts[v][i];
                    if (!changed)
                    {
                        still[v] = true;
                        stillTime[v] = frame.Time;
                        continue;
                    }
                    if (still[v])
                    {
                        lines.Add(new TimedLine(stillTime[v], 0, Id((ulong)v + 1) + ",T=" + string.Join('|', lastParts[v])));
                        still[v] = false;
                    }
                    if (!parts.SequenceEqual(lastParts[v]))
                        line.Append(",T=").Append(string.Join('|', parts.Select((part, i) => part == lastParts[v][i] ? "" : part)));
                    if (speed != lastSpeed[v]) line.Append(",TAS=").Append(speed);
                }
                else line.Append(",T=").Append(string.Join('|', parts)).Append(",TAS=").Append(speed);
                for (int i = 0; i < telemetry.Length; i++)
                    if (telemetry[i] != "" && (!written[v] || telemetry[i] != lastTelemetry[v][i])) line.Append(',').Append(_telemetry[i].Name).Append('=').Append(telemetry[i]);
                lastParts[v] = parts;
                lastSpeed[v] = speed;
                lastTelemetry[v] = telemetry;

                // A removed object comes back as a new one, so it needs all its properties again.
                if (!written[v])
                {
                    Recording.Vehicle vehicle = recording.Vehicles[v];
                    line.Append(",Name=").Append(Escape(vehicle.Name));
                    line.Append(",Type=").Append(vehicle.ObjectType);
                    line.Append(",Color=").Append(vehicle.Color);
                    line.Append(",CallSign=").Append(Escape(vehicle.Callsign));
                    if (vehicle.Registration != "") line.Append(",Registration=").Append(Escape(vehicle.Registration));
                    if (vehicle.Group != "") line.Append(",Group=").Append(Escape(vehicle.Group));
                    if (vehicle.Coalition != "") line.Append(",Coalition=").Append(Escape(vehicle.Coalition));
                    if (vehicle.Country != "") line.Append(",Country=").Append(Escape(vehicle.Country));
                    line.Append(",Pilot=").Append(Escape(PilotAt(recording, v, frame.Time)));
                    written[v] = true;
                }

                lines.Add(new TimedLine(frame.Time, 0, line.ToString()));
            }
        }

        foreach (Recording.VehicleEvent vehicleEvent in recording.Events)
            AddEventLines(lines, recording, vehicleEvent, presence);
        AddHitLines(lines, recording);

        List<Decoys.Decoy> decoys = Decoys.Find(recording);
        for (int i = 0; i < decoys.Count; i++)
            AddDecoyLines(lines, recording, decoys[i], Id(_DECOY_ID_OFFSET + (ulong)i), projection);

        List<Deaths.Death> deaths = Deaths.Infer(recording);
        for (int i = 0; i < deaths.Count; i++)
            AddDeathLines(lines, deaths[i], Id(_EXPLOSION_ID_OFFSET + (ulong)i), projection);

        for (int t = 0; t < recording.Weapons.Length; t++)
            AddWeaponLines(lines, recording, t, projection);

        float[] frameTimes = recording.Frames.Select(frame => frame.Time).ToArray();
        foreach (BulletPath bullet in BulletPath.Resolve(recording))
            bullet.AddLines(lines, frameTimes, projection, OwnerProperties(recording, bullet.Bullet.Vehicle));
        AddTriggerLines(lines, recording, presence);

        string? lastTimeStamp = null;
        foreach (TimedLine line in lines.OrderBy(l => l.Time).ThenBy(l => l.Order))
        {
            string stamp = "#" + Format(line.Time, "0.###");
            if (stamp != lastTimeStamp)
            {
                lastTimeStamp = stamp;
                acmi.Append(stamp).Append('\n');
            }
            acmi.Append(line.Text).Append('\n');
        }

        return acmi.ToString();
    }

    /// <summary>A state's telemetry as text, with an empty one for what the recorder doesn't know.</summary>
    private static string[] TelemetryTexts(Recording.VehicleState state, Recording.Vehicle vehicle)
    {
        if (state.Telemetry == null) return [];
        float[] values = (float[])state.Telemetry.Clone();
        values[Recording.TelemetryIndex.Fuel] = vehicle.FullFuelKilograms > 0f ? values[Recording.TelemetryIndex.Fuel] * vehicle.FullFuelKilograms : float.NaN;
        return values.Select((value, i) => float.IsNaN(value) ? "" : Format(Math.Round(value, 3) + 0d, _telemetry[i].Format)).ToArray();
    }

    /// <summary>What a weapon or bullet takes from the vehicle that fired it: its parent and its side.</summary>
    private static string OwnerProperties(Recording recording, int vehicle)
    {
        if (vehicle < 0 || vehicle >= recording.Vehicles.Length) return "";
        Recording.Vehicle owner = recording.Vehicles[vehicle];
        string text = ",Parent=" + Id((ulong)vehicle + 1) + ",Color=" + owner.Color;
        return owner.Coalition != "" ? text + ",Coalition=" + Escape(owner.Coalition) : text;
    }

    /// <summary>Whether Tacview has the vehicle at a time. A line for one it doesn't would create it again.</summary>
    private static bool IsPresent(Recording.VehicleEvent[] presence, int vehicle, float time)
    {
        Recording.VehicleEvent? last = null;
        foreach (Recording.VehicleEvent e in presence)
            if (e.Vehicle == vehicle && e.Time <= time) last = e;
        return last?.Kind != Recording.EventKind.Left;
    }

    /// <summary>TriggerPressed around each burst of a vehicle's recorded bullets. Only while Tacview has the vehicle, or the line would create it again.</summary>
    private static void AddTriggerLines(List<TimedLine> lines, Recording recording, Recording.VehicleEvent[] presence)
    {
        float end = recording.Frames.Length > 0 ? recording.Frames[^1].Time : 0f;
        foreach (IGrouping<int, Recording.Bullet> fired in recording.Bullets.Where(b => b.Vehicle >= 0 && b.Vehicle < recording.Vehicles.Length && b.SpawnTime >= 0f && b.SpawnTime <= end).GroupBy(b => b.Vehicle))
        {
            float[] times = fired.Select(b => b.SpawnTime).Order().ToArray();
            string id = Id((ulong)fired.Key + 1);
            for (int i = 0; i < times.Length; i++)
            {
                bool first = i == 0 || times[i] - times[i - 1] > _BURST_GAP, last = i == times.Length - 1 || times[i + 1] - times[i] > _BURST_GAP;
                if (first && IsPresent(presence, fired.Key, times[i])) lines.Add(new TimedLine(times[i], 0, id + ",TriggerPressed=1"));
                // A single shot still has to show, so the trigger is held for at least a moment.
                float release = times[i] + _HOLD_GAP;
                if (last && IsPresent(presence, fired.Key, release)) lines.Add(new TimedLine(release, 0, id + ",TriggerPressed=0"));
            }
        }
    }

    /// <summary>
    /// Pilot changes become a new Pilot property, Unoccupied when the pilot left. The rest become Tacview events on object 0.
    /// ACMI has no killer field, so a kill also gets a Message naming both aircraft.
    /// </summary>
    private static void AddEventLines(List<TimedLine> lines, Recording recording, Recording.VehicleEvent vehicleEvent, Recording.VehicleEvent[] presence)
    {
        if (vehicleEvent.Vehicle < 0 || vehicleEvent.Vehicle >= recording.Vehicles.Length) return;
        // A trimmed recording keeps a death from before its start, for the fade. It already happened, so it's no event.
        if (vehicleEvent.Time < 0f) return;

        string id = Id((ulong)vehicleEvent.Vehicle + 1);
        string name = DisplayName(recording.Vehicles[vehicleEvent.Vehicle]);

        switch (vehicleEvent.Kind)
        {
            case Recording.EventKind.Pilot:
                // One that's back in Tacview later gets its pilot then.
                if (!IsPresent(presence, vehicleEvent.Vehicle, vehicleEvent.Time)) break;
                lines.Add(new TimedLine(vehicleEvent.Time, 0, id + ",Pilot=" + Escape(vehicleEvent.Text == "" ? Unoccupied : vehicleEvent.Text)));
                break;

            case Recording.EventKind.Destroyed:
                lines.Add(new TimedLine(vehicleEvent.Time, 0, "0,Event=Destroyed|" + id + "|"));
                lines.Add(new TimedLine(vehicleEvent.Time, 0, id + ",Disabled=1"));
                bool knownKiller = vehicleEvent.Other >= 0 && vehicleEvent.Other < recording.Vehicles.Length;
                if (knownKiller || vehicleEvent.Text != "")
                {
                    string killerIds = knownKiller ? "|" + Id((ulong)vehicleEvent.Other + 1) : "";
                    string killer = knownKiller ? DisplayName(recording.Vehicles[vehicleEvent.Other]) : "";
                    if (vehicleEvent.Text != "") killer = killer == "" ? vehicleEvent.Text : killer + " (" + vehicleEvent.Text + ")";
                    lines.Add(new TimedLine(vehicleEvent.Time, 0, "0,Event=Message|" + id + killerIds + "|" + Escape(name + " was shot down by " + killer)));
                }
                break;

            case Recording.EventKind.Respawned:
                lines.Add(new TimedLine(vehicleEvent.Time, 0, id + ",Disabled=0"));
                break;

            case Recording.EventKind.TakeOff:
                lines.Add(new TimedLine(vehicleEvent.Time, 0, "0,Event=TakenOff|" + id + "|" + Escape(name + " has taken off")));
                break;

            case Recording.EventKind.Landing:
                lines.Add(new TimedLine(vehicleEvent.Time, 0, "0,Event=Landed|" + id + "|" + Escape(name + " has landed")));
                break;
        }
    }

    /// <summary>A message when an aircraft starts hitting another, once for hits that keep coming.</summary>
    private static void AddHitLines(List<TimedLine> lines, Recording recording)
    {
        var lastHits = new Dictionary<(int, int), float>();
        foreach (Recording.VehicleEvent e in recording.Events.Where(e => e.Kind == Recording.EventKind.Hit).OrderBy(e => e.Time))
        {
            if (e.Vehicle < 0 || e.Vehicle >= recording.Vehicles.Length) continue;
            bool again = lastHits.TryGetValue((e.Vehicle, e.Other), out float last) && e.Time - last < _HIT_MESSAGE_GAP;
            lastHits[(e.Vehicle, e.Other)] = e.Time;
            if (again) continue;

            bool known = e.Other >= 0 && e.Other < recording.Vehicles.Length;
            string victim = DisplayName(recording.Vehicles[e.Vehicle]);
            string text = known ? DisplayName(recording.Vehicles[e.Other]) + " hit " + victim : victim + " was hit";
            lines.Add(new TimedLine(e.Time, 0, "0,Event=Message|" + Id((ulong)e.Vehicle + 1) + (known ? "|" + Id((ulong)e.Other + 1) : "") + "|" + Escape(text)));
        }
    }

    /// <summary>A flare or a chaff bundle, falling behind the aircraft that dropped it.</summary>
    private static void AddDecoyLines(List<TimedLine> lines, Recording recording, Decoys.Decoy decoy, string id, FlatWorldProjection projection)
    {
        for (float since = 0f; since < Decoys.Life; since += _BOMB_STEP)
        {
            string line = id + ",T=" + projection.SimpleTransform(decoy.PositionAt(decoy.Time + since));
            if (since == 0f) line += ",Type=Misc+Decoy+" + (decoy.Chaff ? "Chaff" : "Flare") + OwnerProperties(recording, decoy.Vehicle);
            lines.Add(new TimedLine(decoy.Time + since, 0, line));
        }
        lines.Add(new TimedLine(decoy.Time + Decoys.Life, 1, "-" + id));
    }

    /// <summary>
    /// The plane fades out and stays hidden until it respawns, and an explosion grows and fades where it died.
    /// Tacview doesn't animate these itself, so they're written in small steps.
    /// </summary>
    private static void AddDeathLines(List<TimedLine> lines, Deaths.Death death, string explosionId, FlatWorldProjection projection)
    {
        // Tacview interpolates positions between keyframes, but not Visible, so the fade needs steps. A trimmed recording can
        // start after the death, so nothing goes before 0: the fade starts at 0 from how far it had got.
        string planeId = Id((ulong)death.Vehicle + 1);
        float back = Math.Min(death.RespawnTime, death.LeftTime);
        // Ends just before it comes back or leaves, so the last key doesn't land on a removed object.
        float fadeEnd = Math.Min(death.Time + Deaths.PlaneFade, back - _HOLD_GAP);
        float fadeStart = Math.Max(death.Time, 0f);
        if (fadeStart < back) lines.Add(new TimedLine(fadeStart, 0, planeId + ",Visible=" + Format(Deaths.PlaneVisible(fadeStart - death.Time), "0.##")));
        for (int k = 1; death.Time + k * _EFFECT_STEP < fadeEnd - _HOLD_GAP; k++)
            if (death.Time + k * _EFFECT_STEP > fadeStart) lines.Add(new TimedLine(death.Time + k * _EFFECT_STEP, 0, planeId + ",Visible=" + Format(Deaths.PlaneVisible(k * _EFFECT_STEP), "0.##")));
        if (fadeEnd > fadeStart) lines.Add(new TimedLine(fadeEnd, 0, planeId + ",Visible=" + Format(Deaths.PlaneVisible(fadeEnd - death.Time), "0.##")));

        // A plane that turned back on comes back as a new object, which is visible already. One that respawned stays
        // invisible until just before, so it doesn't fade back in over the whole time it was dead.
        if (death.Respawned)
        {
            if (death.RespawnTime - _HOLD_GAP > fadeEnd + _HOLD_GAP / 2f) lines.Add(new TimedLine(death.RespawnTime - _HOLD_GAP, 0, planeId + ",Visible=0"));
            lines.Add(new TimedLine(death.RespawnTime, 1, planeId + ",Visible=1"));
        }

        // Only the steps from 0 on. The first one written creates the explosion.
        if (death.Time + Deaths.ExplosionDuration <= 0f) return;
        int explosionSteps = (int)Math.Round(Deaths.ExplosionDuration / _EFFECT_STEP);
        bool created = false;
        for (int k = 0; k <= explosionSteps; k++)
        {
            float since = k * _EFFECT_STEP;
            if (death.Time + since < 0f) continue;
            (float radius, float visible) = Deaths.Explosion(since);
            string line = explosionId + (!created ? ",T=" + projection.SimpleTransform(death.Position) + ",Type=Misc+Explosion" : "")
                + ",Radius=" + Format(radius, "0.#") + ",Visible=" + Format(visible, "0.##");
            created = true;
            lines.Add(new TimedLine(death.Time + since, 0, line));
        }
        lines.Add(new TimedLine(death.Time + Deaths.ExplosionDuration, 1, "-" + explosionId));
    }

    /// <summary>
    /// A missile or bomb, from launch to where it ended: Weapon+Missile along its samples, or Weapon+Bomb along its fall,
    /// nose along its velocity. Its launcher is its Parent. One that exploded gets a small explosion. Nothing goes before
    /// 0, which a trimmed recording can start after a launch.
    /// </summary>
    private static void AddWeaponLines(List<TimedLine> lines, Recording recording, int track, FlatWorldProjection projection)
    {
        Recording.WeaponTrack weapon = recording.Weapons[track];
        if (weapon.End < 0f) return;
        string id = Id(_WEAPON_ID_OFFSET + (ulong)track);
        bool created = false;

        void Add(float time, Vector3 position, Quaternion rotation)
        {
            if (time < 0f) return;
            string line = id + ",T=" + projection.VehicleTransform(position, rotation);
            if (!created)
            {
                line += ",Type=" + (weapon.Kind == Recording.WeaponKind.Bomb ? "Weapon+Bomb" : "Weapon+Missile") + ",Name=" + Escape(weapon.Name);
                line += OwnerProperties(recording, weapon.Launcher);
                created = true;
            }
            lines.Add(new TimedLine(time, 0, line));
        }

        if (weapon.Kind == Recording.WeaponKind.Bomb)
        {
            Vector3 gravity = recording.Gravity;
            Quaternion Nose(float time) => Weapons.LookRotation(Weapons.BombVelocity(weapon, gravity, time), Vector3.UnitY);
            for (float time = weapon.ReleaseTime; time < weapon.End; time += _BOMB_STEP)
                Add(time, Weapons.BombPosition(weapon, gravity, time), Nose(time));
            Add(weapon.End, weapon.EndPosition, Nose(weapon.End));
        }
        else
        {
            foreach (Recording.WeaponSample sample in recording.WeaponSamples)
                if (sample.Track == track) Add(sample.Time, sample.Position, sample.Rotation);
        }
        if (!created) return;
        lines.Add(new TimedLine(weapon.End, 1, "-" + id));

        if (!weapon.Exploded) return;
        string explosionId = Id(_WEAPON_EXPLOSION_ID_OFFSET + (ulong)track);
        int steps = (int)Math.Round(_WEAPON_EXPLOSION_SECONDS / _EFFECT_STEP);
        for (int k = 0; k <= steps; k++)
        {
            float s = k * _EFFECT_STEP / _WEAPON_EXPLOSION_SECONDS;
            string line = explosionId + (k == 0 ? ",T=" + projection.SimpleTransform(weapon.EndPosition) + ",Type=Misc+Explosion" : "")
                + ",Radius=" + Format(_WEAPON_EXPLOSION_RADIUS * (1f - (1f - s) * (1f - s)), "0.#") + ",Visible=" + Format(1f - s, "0.##");
            lines.Add(new TimedLine(weapon.End + k * _EFFECT_STEP, k == 0 ? 1 : 0, line));
        }
        lines.Add(new TimedLine(weapon.End + _WEAPON_EXPLOSION_SECONDS, 1, "-" + explosionId));
    }

    /// <summary>The vehicle's pilot at a time: the last pilot event up to then, or the pilot it started with. Unoccupied when there's none.</summary>
    private static string PilotAt(Recording recording, int vehicle, float time)
    {
        string pilot = recording.Vehicles[vehicle].Pilot;
        foreach (Recording.VehicleEvent e in recording.Events)
            if (e.Kind == Recording.EventKind.Pilot && e.Vehicle == vehicle && e.Time <= time)
                pilot = e.Text;
        return pilot == "" ? Unoccupied : pilot;
    }

    /// <summary>How an aircraft is named in event texts: its callsign, or its type.</summary>
    private static string DisplayName(Recording.Vehicle vehicle) => vehicle.Callsign != "" ? vehicle.Callsign : vehicle.Name;

    /// <param name="Order">Sorts lines at the same time: positions before removals.</param>
    public readonly record struct TimedLine(double Time, int Order, string Text);

    /// <summary>A bullet's flight, ended at the hit that matches it.</summary>
    public sealed class BulletPath
    {
        public required Recording.Bullet Bullet { get; init; }
        public required Vector3 Gravity { get; init; }
        public double DeathTime { get; set; }
        public Vector3? HitPosition { get; set; }

        public string Id => AcmiWriter.Id(_BULLET_ID_OFFSET + Bullet.Id);

        /// <summary>Straight line plus gravity from the sampled position and velocity.</summary>
        public Vector3 PositionAt(double time)
        {
            float dt = (float)(time - Bullet.SampleTime);
            return Bullet.Position + Bullet.Velocity * dt + Gravity * (0.5f * dt * dt);
        }

        /// <summary>
        /// Builds the paths and ends each bullet at the closest hit within that hit's radius.
        /// The same bullet can be found twice when it spawns right at the edge of a check, so repeats are dropped.
        /// </summary>
        public static List<BulletPath> Resolve(Recording recording)
        {
            var paths = new List<BulletPath>();
            var lastSpawnById = new Dictionary<uint, float>();

            foreach (Recording.Bullet bullet in recording.Bullets.OrderBy(b => b.SpawnTime))
            {
                if (lastSpawnById.TryGetValue(bullet.Id, out float lastSpawn) && bullet.SpawnTime - lastSpawn < 1f) continue;
                lastSpawnById[bullet.Id] = bullet.SpawnTime;

                paths.Add(new BulletPath
                {
                    Bullet = bullet,
                    Gravity = recording.Gravity * bullet.GravityScale,
                    DeathTime = bullet.DeathTime,
                });
            }

            if (paths.Count == 0) return paths;

            // Only bullets that spawned within the longest lifetime before a hit can have caused it.
            double longestLife = paths.Max(p => p.Bullet.DeathTime - p.Bullet.SpawnTime);
            double[] spawnTimes = paths.Select(p => (double)p.Bullet.SpawnTime).ToArray();

            // The death sub-emitter spawns several particles per bullet, and other hits can land in between them.
            // Only the first hit at a spot within a short time may end a bullet.
            var recentHits = new List<Recording.Hit>();
            foreach (Recording.Hit hit in recording.Hits.OrderBy(h => h.Time))
            {
                recentHits.RemoveAll(h => hit.Time - h.Time > 0.1f);
                bool repeat = recentHits.Any(h => Vector3.Distance(hit.Position, h.Position) < 1f);
                recentHits.Add(hit);
                if (repeat) continue;

                int first = LowerBound(spawnTimes, hit.Time - longestLife);
                BulletPath? closest = null;
                float closestDistance = hit.Radius;

                for (int i = first; i < paths.Count && spawnTimes[i] <= hit.Time; i++)
                {
                    BulletPath path = paths[i];
                    if (path.DeathTime < hit.Time) continue;

                    float distance = Vector3.Distance(path.PositionAt(hit.Time), hit.Position);
                    if (distance > closestDistance) continue;

                    closest = path;
                    closestDistance = distance;
                }

                if (closest == null) continue;
                closest.DeathTime = hit.Time;
                closest.HitPosition = hit.Position;
            }

            return paths;
        }

        /// <summary>Writes the bullet at its spawn, at every recording frame it lives through, and where it dies.</summary>
        internal void AddLines(List<TimedLine> lines, float[] frameTimes, FlatWorldProjection projection, string owner)
        {
            double spawn = Bullet.SpawnTime;
            lines.Add(new TimedLine(spawn, 0, Id + ",T=" + projection.SimpleTransform(PositionAt(spawn)) + ",Type=Projectile+Bullet" + owner));

            for (int i = LowerBound(frameTimes, spawn); i < frameTimes.Length && frameTimes[i] < DeathTime; i++)
                if (frameTimes[i] > spawn)
                    lines.Add(new TimedLine(frameTimes[i], 0, Id + ",T=" + projection.SimpleTransform(PositionAt(frameTimes[i]))));

            Vector3 end = HitPosition ?? PositionAt(DeathTime);
            lines.Add(new TimedLine(DeathTime, 0, Id + ",T=" + projection.SimpleTransform(end)));
            lines.Add(new TimedLine(DeathTime, 1, "-" + Id));
        }

        private static int LowerBound(float[] sorted, double value)
        {
            int low = 0, high = sorted.Length;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (sorted[mid] < value) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        private static int LowerBound(double[] sorted, double value)
        {
            int low = 0, high = sorted.Length;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (sorted[mid] < value) low = mid + 1;
                else high = mid;
            }
            return low;
        }
    }

    /// <summary>Object ids are hexadecimal without a prefix or leading zeros.</summary>
    private static string Id(ulong id) => id.ToString("X", CultureInfo.InvariantCulture);

    public static string Format(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>A comma ends an ACMI property, so commas in text values need a backslash.</summary>
    public static string Escape(string text) => text.Replace(",", "\\,").Replace("\r", "").Replace("\n", " ");
}

/// <summary>
/// Places Unity world positions on Tacview's globe. North is -Z and east is -X.
/// Longitude and latitude are offsets from the reference point in the header.
/// </summary>
/// <remarks>
/// One degree of longitude gets shorter away from the equator, so its length is taken at the latitude of the position.
/// That keeps distances on the globe equal to the ones in the world.
/// https://en.wikipedia.org/wiki/Geographic_coordinate_system#Length_of_a_degree
/// </remarks>
public sealed class FlatWorldProjection(double referenceLatitude, double seaLevel)
{
    private readonly double _metersPerDegreeLatitude = MetersPerDegreeLatitude(referenceLatitude * Math.PI / 180d);

    public readonly record struct Projected(double Longitude, double Latitude, double Altitude, double East, double North, double Convergence);

    public Projected Project(Vector3 p)
    {
        double east = -p.X;
        double north = -p.Z;

        double latitude = north / _metersPerDegreeLatitude;
        double phi = (referenceLatitude + latitude) * Math.PI / 180d;
        double longitude = east / MetersPerDegreeLongitude(phi);

        // How far flat world north is rotated clockwise from true north here, in degrees.
        double convergence = longitude * Math.Sin(phi);

        return new Projected(longitude, latitude, p.Y - seaLevel, east, north, convergence);
    }

    /// <summary>Project, the other way.</summary>
    public Vector3 Unproject(double longitude, double latitude, double altitude, out double convergence)
    {
        double phi = (referenceLatitude + latitude) * Math.PI / 180d;
        convergence = longitude * Math.Sin(phi);
        return new Vector3((float)(-longitude * MetersPerDegreeLongitude(phi)), (float)(altitude + seaLevel), (float)(-latitude * _metersPerDegreeLatitude));
    }

    /// <summary>Attitude, the other way. Unity turns around z first, then x, then y.</summary>
    public static Quaternion FromAttitude(double roll, double pitch, double heading)
    {
        const double toRadians = Math.PI / 180d;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)((heading - 180d) * toRadians))
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(-pitch * toRadians))
            * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(-roll * toRadians)));
    }

    /// <summary>Longitude|Latitude|Altitude|Roll|Pitch|Yaw|U|V|Heading</summary>
    public string VehicleTransform(Vector3 position, Quaternion rotation)
    {
        Projected p = Project(position);
        (double roll, double pitch, double heading) = Attitude(rotation);
        double yaw = Repeat(heading + p.Convergence, 360d);

        return Position(p)
            + "|" + Angle(roll)
            + "|" + Angle(pitch)
            + "|" + Angle(yaw, wrap: true)
            + "|" + NativePosition(p)
            + "|" + Angle(heading, wrap: true);
    }

    /// <summary>Longitude|Latitude|Altitude|U|V, for objects without a rotation like bullets.</summary>
    public string SimpleTransform(Vector3 position)
    {
        Projected p = Project(position);
        return Position(p) + "|" + NativePosition(p);
    }

    /// <summary>
    /// Tacview's roll is positive rolling right, pitch is positive nose up, and heading is clockwise from flat world north.
    /// Unity's euler angles have the opposite sign for roll and pitch, and its zero heading faces +Z, which is south here.
    /// </summary>
    public static (double Roll, double Pitch, double Heading) Attitude(Quaternion rotation)
    {
        Vector3 euler = UnityEuler(rotation);
        return (-Wrap180(euler.Z), -Wrap180(euler.X), Repeat(euler.Y + 180d, 360d));
    }

    /// <summary>Matches Unity's Quaternion.eulerAngles, which applies Z, then X, then Y. Results are in degrees from 0 to 360.</summary>
    public static Vector3 UnityEuler(Quaternion q)
    {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;

        double m00 = 1 - 2 * (y * y + z * z);
        double m02 = 2 * (x * z + w * y);
        double m10 = 2 * (x * y + w * z);
        double m11 = 1 - 2 * (x * x + z * z);
        double m12 = 2 * (y * z - w * x);
        double m20 = 2 * (x * z - w * y);
        double m22 = 1 - 2 * (x * x + y * y);

        double pitch, yaw, roll;
        double sinPitch = Math.Clamp(-m12, -1d, 1d);

        if (Math.Abs(sinPitch) < 0.999999d)
        {
            pitch = Math.Asin(sinPitch);
            yaw = Math.Atan2(m02, m22);
            roll = Math.Atan2(m10, m11);
        }
        else
        {
            // Straight up or down, where yaw and roll turn around the same axis. Put it all in yaw.
            pitch = Math.Sign(sinPitch) * Math.PI / 2d;
            yaw = Math.Atan2(-m20, m00);
            roll = 0d;
        }

        const double toDegrees = 180d / Math.PI;
        return new Vector3(
            (float)Repeat(pitch * toDegrees, 360d),
            (float)Repeat(yaw * toDegrees, 360d),
            (float)Repeat(roll * toDegrees, 360d));
    }

    private static string Position(Projected p) =>
        Number(p.Longitude, 9) // 0.1 mm.
        + "|" + Number(p.Latitude, 9)
        + "|" + Number(p.Altitude, 3);

    /// <summary>Rounds before wrapping, so 359.999 comes out as 0 and not 360, and never prints -0.</summary>
    private static string Angle(double degrees, bool wrap = false)
    {
        double rounded = Math.Round(degrees, 3);
        if (wrap) rounded = Repeat(rounded, 360d);
        return AcmiWriter.Format(rounded + 0d, "0.###");
    }

    /// <summary>Rounds first, so it never prints -0.</summary>
    private static string Number(double value, int decimals) => AcmiWriter.Format(Math.Round(value, decimals) + 0d, "0.#########");

    private static string NativePosition(Projected p) =>
        Number(p.East, 3) + "|" + Number(p.North, 3);

    private static double MetersPerDegreeLatitude(double phi) =>
        111132.92d - 559.82d * Math.Cos(2d * phi) + 1.175d * Math.Cos(4d * phi);

    private static double MetersPerDegreeLongitude(double phi) =>
        111412.84d * Math.Cos(phi) - 93.5d * Math.Cos(3d * phi) + 0.118d * Math.Cos(5d * phi);

    private static double Repeat(double value, double length) => value - Math.Floor(value / length) * length;

    private static double Wrap180(double degrees) => Repeat(degrees + 180d, 360d) - 180d;
}
