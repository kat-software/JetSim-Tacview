
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>
/// Reads an ACMI 2.x file from any game into a recording, for the compact format.
/// https://raia-software-inc.gitbook.io/tacview/technical-documentation/acmi-telemetry-file-format
/// </summary>
/// <remarks>
/// A recording has every vehicle in every frame, so the objects' own samples are put on frames of their own, and an object
/// that comes back, or whose pilot respawns in a new one, goes on as the same vehicle. What an ACMI file doesn't say, such as
/// who fired a missile or that a removed aircraft was shot down, is worked out from what was close by.
/// </remarks>
public static class AcmiReader
{
    private const double _FRAME_SECONDS = 0.25d; // As the recorder.
    private const int _MAX_SLOTS = Compact.MaxCount - 1; // Frames times vehicles. A longer file gets fewer frames.
    private const double _CURVE_GAP = 10d; // Seconds between samples that are still joined with a curve. Further apart, a line.
    private const double _CHUTE_SECONDS = 15d, _DEBRIS_SECONDS = 3d; // How long before its removal an aircraft's parachute and debris can appear.
    private const double _KILL_SECONDS = 60d; // And the weapon that brought it down can have hit.
    private const float _DEBRIS_RANGE = 300f, _KILL_RANGE = 80f, _LAUNCH_RANGE = 250f, _GUN_RANGE = 150f, _DECOY_RANGE = 250f; // Metres.
    private const double _DECOY_TOGETHER = 0.2d; // Seconds between flares that count as one drop.
    private const double _WEAPON_STEP = 0.1d; // Seconds between a weapon's samples, at least.
    private const double _END = 0.5d; // Seconds. What's removed this close to the end of the file was only there until its end.

    /// <summary>What the file says it was recorded with, when the recorder here wrote it.</summary>
    private const string _OWN = "JetSim Tacview";

    private static readonly Vector3 _gravity = new(0f, -9.81f, 0f);

    public static bool IsAcmi(string fileName) => fileName.EndsWith(".acmi", StringComparison.OrdinalIgnoreCase);

    /// <summary>The .jstc file's name for an ACMI file's.</summary>
    public static string CompactName(string fileName)
    {
        string name = Path.GetFileName(fileName);
        foreach (string extension in new[] { ".acmi", ".zip", ".txt" })
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
        return name + Recording.CompactExtension;
    }

    /// <summary>Reads a .txt.acmi, .zip.acmi or .acmi file, whichever it is inside.</summary>
    public static Recording Read(Stream file)
    {
        if (!file.CanSeek)
        {
            var copy = new MemoryStream();
            file.CopyTo(copy);
            copy.Position = 0;
            file = copy;
        }
        var start = new byte[2];
        int got = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        file.Position = 0;
        if (got < 2) throw new FormatException("It's empty.");
        if (start[0] == 'P' && start[1] == 'K')
        {
            using ZipArchive? zip = OpenZip(file);
            if (zip == null)
            {
                using Stream rest = CutOffZip(file);
                return ReadText(rest);
            }
            ZipArchiveEntry? entry = zip.Entries.FirstOrDefault(e => IsAcmi(e.Name)) ?? zip.Entries.FirstOrDefault(e => e.Length > 0);
            if (entry == null) throw new FormatException("There's nothing in it.");
            using Stream unzipped = entry.Open();
            return ReadText(unzipped);
        }
        if (start[0] == 0x1F && start[1] == 0x8B)
        {
            using var unzipped = new GZipStream(file, CompressionMode.Decompress, leaveOpen: true);
            return ReadText(unzipped);
        }
        if (start[0] == '7' && start[1] == 'z') throw new FormatException("It's a 7z archive. Open it in Tacview and save it as .zip.acmi.");
        return ReadText(file);
    }

    private static ZipArchive? OpenZip(Stream file)
    {
        try
        {
            return new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>What's in a zip that was never finished, as when the game crashed: its first file, without the list at the end.</summary>
    private static DeflateStream CutOffZip(Stream file)
    {
        const int size = 30, nameLength = 26, extraLength = 28, method = 8, deflate = 8;
        var header = new byte[size];
        file.Position = 0;
        if (file.ReadAtLeast(header, size, throwOnEndOfStream: false) < size || header[2] != 3 || header[3] != 4 || header[method] != deflate) throw new FormatException("The zip is damaged.");
        file.Position = size + (header[nameLength] | header[nameLength + 1] << 8) + (header[extraLength] | header[extraLength + 1] << 8);
        return new DeflateStream(file, CompressionMode.Decompress, leaveOpen: true);
    }

    private static Recording ReadText(Stream text)
    {
        using var reader = new StreamReader(text, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return new Builder(Parse(new Lines(reader))).Build();
    }

    /// <summary>Lines, without a last one that was cut off in the middle, or what's after the end of a cut off zip.</summary>
    private sealed class Lines(TextReader reader)
    {
        private readonly char[] _buffer = new char[1 << 16];
        private readonly StringBuilder _line = new();
        private int _at, _count;

        public string? ReadLine()
        {
            _line.Clear();
            while (true)
            {
                int end = Array.IndexOf(_buffer, '\n', _at, _count - _at);
                if (end >= 0)
                {
                    _line.Append(_buffer, _at, end - _at);
                    _at = end + 1;
                    return Text();
                }
                _line.Append(_buffer, _at, _count - _at);
                _at = 0;
                _count = Fill();
                if (_count == 0) return null;
            }
        }

        private string Text()
        {
            if (_line.Length > 0 && _line[^1] == '\r') _line.Length--;
            return _line.ToString();
        }

        private int Fill()
        {
            try
            {
                return reader.Read(_buffer, 0, _buffer.Length);
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                return 0;
            }
        }
    }

    #region PARSING

    private readonly record struct Sample(double Time, double Longitude, double Latitude, double Altitude, double U, double V, double Roll, double Pitch, double Yaw, double Heading);

    private readonly record struct Change(double Time, string Value);

    private sealed class Thing(ulong id)
    {
        public readonly ulong Id = id;
        public readonly List<Sample> Samples = [];
        public readonly Dictionary<string, List<Change>> Properties = [];
        public double Removed = double.NaN;
        public bool HasRotation, HasGlobe, HasFlat;
        public Sample Last = new(0d, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

        // Worked out once everything's read.
        public Vector3[] Places = [];
        public Quaternion[] Rotations = [];
        public string[] Tags = [];
        public int Vehicle = -1;

        public double Start => Samples[0].Time;
        public double End => double.IsNaN(Removed) ? Samples[^1].Time : Math.Max(Removed, Samples[^1].Time);
        public string Text(string name) => Properties.TryGetValue(name, out List<Change>? changes) ? changes[0].Value : "";
        public List<Change> All(string name) => Properties.TryGetValue(name, out List<Change>? changes) ? changes : [];
        public bool Is(string tag) => Array.IndexOf(Tags, tag) >= 0;
    }

    private sealed record Happening(double Time, string Kind, string[] Parts);

    private sealed class ParsedFile
    {
        public readonly Dictionary<string, string> Global = [];
        public readonly List<Thing> Things = [];
        public readonly List<Happening> Events = [];
        public double End = double.NegativeInfinity;

        public string Text(string name) => Global.TryGetValue(name, out string? value) ? value : "";
    }

    private static ParsedFile Parse(Lines reader)
    {
        string? first = reader.ReadLine()?.Trim('﻿', ' ', '\t', '\r');
        string version = reader.ReadLine()?.Trim() ?? "";
        if (first == null || !first.StartsWith("FileType=text/acmi", StringComparison.OrdinalIgnoreCase)) throw new FormatException("It isn't an ACMI file: it doesn't start with FileType=text/acmi/tacview.");
        if (!version.StartsWith("FileVersion=2", StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"It's ACMI {version[(version.IndexOf('=') + 1)..]}, and only 2.x is supported. Open it in Tacview and save it again.");

        var file = new ParsedFile();
        var alive = new Dictionary<ulong, Thing>();
        double time = 0d;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0 || line.StartsWith("//")) continue;
            // A text with line breaks has a backslash at the end of each of its lines.
            if (line[^1] == '\\')
            {
                var whole = new StringBuilder(line);
                while (whole.Length > 0 && whole[^1] == '\\' && reader.ReadLine() is string next)
                {
                    whole[^1] = '\n';
                    whole.Append(next);
                }
                line = whole.ToString();
            }

            if (line[0] == '#')
            {
                double stamp = Number(line.AsSpan(1));
                if (double.IsFinite(stamp)) time = stamp;
                continue;
            }
            if (line[0] == '-')
            {
                if (ulong.TryParse(line.AsSpan(1).Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong gone) && alive.Remove(gone, out Thing? removed)) removed.Removed = time;
                continue;
            }

            int comma = NextComma(line, 0);
            if (!ulong.TryParse(line.AsSpan(0, comma).Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id)) continue;
            Thing? thing = null;
            if (id != 0 && !alive.TryGetValue(id, out thing))
            {
                thing = new Thing(id);
                alive.Add(id, thing);
                file.Things.Add(thing);
            }

            for (int at = comma + 1; at < line.Length;)
            {
                int end = NextComma(line, at);
                int equals = line.IndexOf('=', at, end - at);
                if (equals > at) AddProperty(file, thing, time, line.AsSpan(at, equals - at).Trim(), line.AsSpan(equals + 1, end - equals - 1));
                at = end + 1;
            }
        }

        foreach (Thing thing in file.Things) Finish(file, thing);
        return file;
    }

    private static void AddProperty(ParsedFile file, Thing? thing, double time, ReadOnlySpan<char> name, ReadOnlySpan<char> value)
    {
        if (thing != null)
        {
            if (name.SequenceEqual("T")) AddSample(thing, time, value);
            else if (Wanted(name)) AddChange(thing, name.ToString(), new Change(time, Unescape(value)));
            return;
        }
        if (name.SequenceEqual("Event"))
        {
            string[] parts = Unescape(value).Split('|');
            file.Events.Add(new Happening(time, parts[0], parts[1..]));
        }
        else file.Global.TryAdd(name.ToString(), Unescape(value));
    }

    /// <summary>Lines can come out of order, and an object's last place at a time is the one that counts.</summary>
    private static void Finish(ParsedFile file, Thing thing)
    {
        if (thing.Samples.Count == 0) return;
        var kept = new List<Sample>(thing.Samples.Count);
        foreach (Sample sample in thing.Samples.OrderBy(s => s.Time))
            if (kept.Count > 0 && sample.Time - kept[^1].Time < 1e-4) kept[^1] = sample;
            else kept.Add(sample);
        thing.Samples.Clear();
        thing.Samples.AddRange(kept);
        foreach (List<Change> changes in thing.Properties.Values) changes.Sort((a, b) => a.Time.CompareTo(b.Time));
        thing.Tags = thing.Text("Type").Split('+');
        file.End = Math.Max(file.End, thing.End);
    }

    /// <summary>Where the next comma that isn't escaped is, or the end.</summary>
    private static int NextComma(string line, int from)
    {
        for (int i = from; i < line.Length; i++)
        {
            if (line[i] == '\\') i++;
            else if (line[i] == ',') return i;
        }
        return line.Length;
    }

    private static string Unescape(ReadOnlySpan<char> text) => text.ToString().Replace("\\,", ",").Trim();

    private static double Number(ReadOnlySpan<char> text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN;

    private static ulong? ObjectId(string text) => ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id) ? id : null;

    private static bool Wanted(ReadOnlySpan<char> name) => name is "Name" or "Type" or "Color" or "Coalition" or "CallSign" or "Pilot" or "Group" or "Country" or "Registration" or "Parent" or "TAS"
        or "Health" or "Disabled" || name.StartsWith("FuelWeight");

    private static void AddChange(Thing thing, string name, Change change)
    {
        if (!thing.Properties.TryGetValue(name, out List<Change>? changes)) thing.Properties.Add(name, changes = []);
        if (changes.Count == 0 || changes[^1].Value != change.Value) changes.Add(change);
    }

    /// <summary>Longitude|Latitude|Altitude, then Roll|Pitch|Yaw with six or nine, then U|V with five or nine, then Heading. An empty one stays as it was.</summary>
    private static void AddSample(Thing thing, double time, ReadOnlySpan<char> text)
    {
        Span<double> values = stackalloc double[9];
        values.Fill(double.NaN);
        int count = 0;
        for (int at = 0; at <= text.Length; count++)
        {
            int length = text[at..].IndexOf('|');
            if (length < 0) length = text.Length - at;
            if (count < values.Length) values[count] = Number(text.Slice(at, length));
            at += length + 1;
        }

        Sample last = thing.Last;
        Sample sample = last with { Time = time, Longitude = Or(values[0], last.Longitude), Latitude = Or(values[1], last.Latitude), Altitude = Or(values[2], last.Altitude) };
        if (count == 5) sample = sample with { U = Or(values[3], last.U), V = Or(values[4], last.V) };
        else if (count >= 6)
        {
            if (double.IsFinite(values[3]) || double.IsFinite(values[4]) || double.IsFinite(values[5])) thing.HasRotation = true;
            sample = sample with
            {
                Roll = Or(values[3], last.Roll), Pitch = Or(values[4], last.Pitch), Yaw = Or(values[5], last.Yaw),
                U = Or(values[6], last.U), V = Or(values[7], last.V), Heading = Or(values[8], last.Heading),
            };
        }
        thing.Last = sample;
        if (double.IsFinite(sample.Longitude) && double.IsFinite(sample.Latitude)) thing.HasGlobe = true;
        if (double.IsFinite(sample.U) && double.IsFinite(sample.V)) thing.HasFlat = true;
        if (thing.HasGlobe || thing.HasFlat) thing.Samples.Add(sample);
    }

    private static double Or(double value, double before) => double.IsFinite(value) ? value : before;

    #endregion // PARSING

    #region BUILDING

    /// <summary>One of the recording's vehicles: an aircraft's objects, one after the other.</summary>
    private sealed class Slot
    {
        public readonly List<Thing> Lives = [];
        public Thing Last => Lives[^1];
        public bool Has(ulong? id) => Lives.Exists(l => l.Id == id);
    }

    /// <summary>Where and when a missile, bomb or bullet ended, and who fired it.</summary>
    private readonly record struct WeaponEnd(double Time, Vector3 Place, int Owner);

    private sealed class Builder(ParsedFile file)
    {
        private readonly bool _own = file.Text("DataRecorder").StartsWith(_OWN, StringComparison.Ordinal);
        private readonly List<Thing> _things = file.Things.Where(t => t.Samples.Count > 0 && t.Text("Type") != "").ToList();
        private readonly List<Slot> _slots = [];
        private readonly List<Recording.VehicleEvent> _events = [];
        private readonly List<Recording.WeaponTrack> _weapons = [];
        private readonly List<Recording.WeaponSample> _weaponSamples = [];
        private readonly List<WeaponEnd> _ends = [];
        private double _start;
        private double _end;

        public Recording Build()
        {
            if (file.Text("PlaybackDelay") != "" || file.Text("PlaybackKey") != "")
                throw new FormatException("The server it was recorded on scrambled the positions (PlaybackDelay), so players couldn't watch it during the fight. Only Tacview can read those.");
            List<Thing> vehicles = Vehicles();
            // Either on the globe or on the game's own flat map, whichever the vehicles are.
            bool globe = vehicles.Exists(v => v.HasGlobe);
            vehicles.RemoveAll(v => globe ? !v.HasGlobe : !v.HasFlat);
            if (vehicles.Count == 0) throw new FormatException("There are no aircraft or other vehicles in it.");
            _start = vehicles.Min(v => v.Start);
            _end = vehicles.Max(v => v.End);

            (double longitude, double latitude) = globe ? PlaceOnGlobe(vehicles) : PlaceOnMap(vehicles);
            MakeSlots(vehicles);
            foreach (Thing thing in _things.Where(t => IsWeapon(t) && t.Start >= _start && t.Start <= _end).OrderBy(t => t.Start)) AddWeapon(thing);
            List<Recording.Bullet> bullets = Bullets();
            AddDecoys("Flare", Recording.EventKind.Flares);
            AddDecoys("Chaff", Recording.EventKind.Chaff);
            for (int v = 0; v < _slots.Count; v++) AddLives(v);
            AddTakeOffsAndLandings();

            return new Recording
            {
                ReferenceLatitude = latitude,
                ReferenceLongitude = longitude,
                SeaLevel = 0d,
                StartUtc = Date(),
                Gravity = _gravity,
                RecordedBy = file.Text("Author"),
                Title = file.Text("Title"),
                Comments = file.Text("Comments"),
                Vehicles = _slots.Select(Describe).ToArray(),
                Frames = Frames(),
                Bullets = [.. bullets],
                Hits = [],
                Events = _events.OrderBy(e => e.Time).ToArray(),
                Weapons = [.. _weapons],
                WeaponSamples = _weaponSamples.OrderBy(s => s.Time).ToArray(),
            };
        }

        /// <summary>
        /// The aircraft that move, and every ground vehicle and ship that isn't a static object. Parked aircraft are left out,
        /// since a busy airfield has dozens, unless none of them fly. A ship or a SAM site matters even if it never moves.
        /// </summary>
        private List<Thing> Vehicles()
        {
            if (_own) return _things.Where(t => IsAircraft(t) || IsVehicle(t)).ToList();
            List<Thing> aircraft = _things.Where(IsAircraft).ToList();
            List<Thing> moving = aircraft.Where(Moves).ToList();
            if (moving.Count > 0) aircraft = moving;
            return _things.Where(t => aircraft.Contains(t) || IsVehicle(t) && !IsAircraft(t)).ToList();
        }

        private static bool IsAircraft(Thing t) => (t.Is("Air") || t.Is("FixedWing") || t.Is("Rotorcraft")) && !t.Is("Parachutist") && !t.Is("Human") && !t.Is("Weapon");

        private static bool IsVehicle(Thing t) => (t.Is("Ground") || t.Is("Sea") || t.Is("Vehicle") || t.Is("Watercraft")) && !t.Is("Static") && !t.Is("Human") && !t.Is("Weapon");

        private static bool Moves(Thing thing)
        {
            Sample first = thing.Samples[0];
            foreach (Sample s in thing.Samples)
                if (Math.Abs(s.Longitude - first.Longitude) > 1e-4 || Math.Abs(s.Latitude - first.Latitude) > 1e-4 || Math.Abs(s.U - first.U) > 10d || Math.Abs(s.V - first.V) > 10d) return true;
            return false;
        }

        /// <summary>Puts everything on a flat world around the middle of the flying. A recording from a VRChat world goes back to where it was.</summary>
        private (double Longitude, double Latitude) PlaceOnGlobe(List<Thing> vehicles)
        {
            double fileLongitude = Or(Number(file.Text("ReferenceLongitude")), 0d), fileLatitude = Or(Number(file.Text("ReferenceLatitude")), 0d);
            double longitude = fileLongitude, latitude = fileLatitude;
            if (!_own)
            {
                // Longitudes are taken from the first one, so a file across the date line has its middle there too.
                double first = vehicles[0].Samples[^1].Longitude;
                IEnumerable<Sample> samples = vehicles.SelectMany(v => v.Samples);
                longitude = Wrap180(fileLongitude + first + Median(samples.Select(s => Wrap180(s.Longitude - first))));
                latitude = fileLatitude + Median(samples.Select(s => s.Latitude));
            }
            // As the compact format rounds them.
            longitude = Math.Round(longitude, 7);
            latitude = Math.Round(latitude, 7);

            var projection = new FlatWorldProjection(latitude, 0d);
            foreach (Thing thing in _things.Where(t => t.HasGlobe))
            {
                int count = thing.Samples.Count;
                thing.Places = new Vector3[count];
                thing.Rotations = new Quaternion[count];
                for (int i = 0; i < count; i++)
                {
                    Sample s = thing.Samples[i];
                    thing.Places[i] = projection.Unproject(Wrap180(Or(s.Longitude, 0d) + fileLongitude - longitude), Or(s.Latitude, 0d) + fileLatitude - latitude, Or(s.Altitude, 0d), out double convergence);
                    thing.Rotations[i] = FlatWorldProjection.FromAttitude(Or(s.Roll, 0d), Or(s.Pitch, 0d), Or(s.Yaw, 0d) - convergence);
                }
                if (!thing.HasRotation) PointAlong(thing);
            }
            return (longitude, latitude);
        }

        /// <summary>For games without a globe, whose objects only have U and V.</summary>
        private (double Longitude, double Latitude) PlaceOnMap(List<Thing> vehicles)
        {
            double east = Median(vehicles.SelectMany(v => v.Samples).Select(s => s.U)), north = Median(vehicles.SelectMany(v => v.Samples).Select(s => s.V));
            foreach (Thing thing in _things.Where(t => t.HasFlat))
            {
                int count = thing.Samples.Count;
                thing.Places = new Vector3[count];
                thing.Rotations = new Quaternion[count];
                for (int i = 0; i < count; i++)
                {
                    Sample s = thing.Samples[i];
                    thing.Places[i] = new Vector3((float)(east - Or(s.U, 0d)), (float)Or(s.Altitude, 0d), (float)(north - Or(s.V, 0d)));
                    thing.Rotations[i] = FlatWorldProjection.FromAttitude(Or(s.Roll, 0d), Or(s.Pitch, 0d), Or(s.Heading, Or(s.Yaw, 0d)));
                }
                if (!thing.HasRotation) PointAlong(thing);
            }
            return (Or(Number(file.Text("ReferenceLongitude")), 0d), Or(Number(file.Text("ReferenceLatitude")), 0d));
        }

        /// <summary>Its nose along the way it goes.</summary>
        private static void PointAlong(Thing thing)
        {
            int count = thing.Places.Length;
            for (int i = 0; i < count; i++)
            {
                Vector3 way = thing.Places[Math.Min(i + 1, count - 1)] - thing.Places[Math.Max(i - 1, 0)];
                thing.Rotations[i] = way.LengthSquared() > 0.01f ? Weapons.LookRotation(way, Vector3.UnitY) : i > 0 ? thing.Rotations[i - 1] : Quaternion.Identity;
            }
        }

        private static double Median(IEnumerable<double> values)
        {
            double[] sorted = values.Where(double.IsFinite).Order().ToArray();
            return sorted.Length > 0 ? sorted[sorted.Length / 2] : 0d;
        }

        private static double Wrap180(double degrees) => degrees - 360d * Math.Floor((degrees + 180d) / 360d);

        /// <summary>The compact format counts seconds from 1970, and games have missions from before. Those are dated to when they were recorded.</summary>
        private DateTime Date()
        {
            foreach (string name in new[] { "ReferenceTime", "RecordingTime" })
            {
                if (!DateTime.TryParse(file.Text(name), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime date)) continue;
                date = date.AddSeconds(_start);
                if (date >= DateTime.UnixEpoch && date < DateTime.UnixEpoch.AddSeconds(int.MaxValue)) return date;
            }
            return DateTime.UnixEpoch;
        }

        /// <summary>An object that comes back with its ID, or a pilot's next aircraft of the same kind, goes on as the same vehicle.</summary>
        private void MakeSlots(List<Thing> vehicles)
        {
            foreach (Thing thing in vehicles.OrderBy(v => v.Start))
            {
                string pilot = thing.Text("Pilot");
                Slot? slot = _slots.Find(s => !double.IsNaN(s.Last.Removed) && s.Last.End <= thing.Start + 1e-3
                    && s.Last.Text("Name") == thing.Text("Name") && s.Last.Text("Color") == thing.Text("Color")
                    && (s.Last.Id == thing.Id || pilot != "" && s.Last.Text("Pilot") == pilot && s.Last.Text("CallSign") == thing.Text("CallSign")));
                if (slot == null) _slots.Add(slot = new Slot());
                slot.Lives.Add(thing);
                thing.Vehicle = _slots.IndexOf(slot);
            }
        }

        private static string Pilot(string name) => name == AcmiWriter.Unoccupied ? "" : name;

        /// <summary>One that gets in later is an event.</summary>
        private static string FirstPilot(Slot slot) => slot.Lives[0].All("Pilot") is { Count: > 0 } pilots && pilots[0].Time <= slot.Lives[0].Start ? Pilot(pilots[0].Value) : "";

        private static Recording.Vehicle Describe(Slot slot)
        {
            Thing first = slot.Lives[0];
            string name = first.Text("Name"), color = first.Text("Color"), callsign = first.Text("CallSign"), group = first.Text("Group");
            return new Recording.Vehicle(name != "" ? name : "Aircraft", first.Text("Type"), color != "" ? color : "Grey", callsign != "" ? callsign : group, FirstPilot(slot),
                first.Text("Registration"), group, first.Text("Coalition"), first.Text("Country"), (float)slot.Lives.Max(FullFuel));
        }

        private Recording.Frame[] Frames()
        {
            double length = Math.Max(_end - _start, 0d);
            double step = Math.Max(_FRAME_SECONDS, length * _slots.Count / _MAX_SLOTS * 1.01);
            int count = (int)Math.Ceiling(length / step) + 1;
            var frames = new Recording.Frame[count];
            for (int f = 0; f < count; f++) frames[f] = new Recording.Frame((float)Math.Min(f * step, length), new Recording.VehicleState[_slots.Count]);
            for (int v = 0; v < _slots.Count; v++)
            {
                double fullFuel = _slots[v].Lives.Max(FullFuel);
                Thing[] lives = [.. _slots[v].Lives];
                Track[] tracks = lives.Select(l => new Track(l, fullFuel)).ToArray();
                int life = 0;
                for (int f = 0; f < count; f++)
                {
                    double time = Math.Min(f * step, length) + _start;
                    while (life + 1 < lives.Length && lives[life + 1].Start <= time) life++;
                    frames[f].States[v] = tracks[life].At(time);
                }
            }
            return frames;
        }

        /// <summary>How close something gets to a vehicle at a time, or infinity while the vehicle isn't there.</summary>
        private float Distance(int vehicle, double time, Vector3 place)
        {
            foreach (Thing life in _slots[vehicle].Lives)
                if (time >= life.Start - 0.5d && time <= life.End + 0.5d) return Vector3.Distance(PlaceAt(life, time), place);
            return float.PositiveInfinity;
        }

        /// <summary>The vehicle a thing came from: its parent, or the closest one, of its side when that's known.</summary>
        private int Owner(Thing thing, float range)
        {
            if (ObjectId(thing.Text("Parent")) is ulong parent)
            {
                int known = _slots.FindIndex(s => s.Has(parent));
                if (known >= 0) return known;
            }
            string color = thing.Text("Color");
            bool hasSide = !thing.Is("Decoy") && _slots.Exists(s => s.Lives[0].Text("Color") == color);
            int closest = -1;
            for (int v = 0; v < _slots.Count; v++)
            {
                if (hasSide && _slots[v].Lives[0].Text("Color") != color) continue;
                float distance = Distance(v, thing.Start, thing.Places[0]);
                if (distance >= range) continue;
                range = distance;
                closest = v;
            }
            return closest;
        }

        private float At(double time) => (float)(time - _start);

        private void Add(double time, Recording.EventKind kind, int vehicle, int other = -1, string text = "") =>
            _events.Add(new Recording.VehicleEvent(Math.Max(At(time), 0f), kind, vehicle, other, text));

        private bool EndedEarly(Thing thing) => !double.IsNaN(thing.Removed) && thing.Removed < file.End - _END;

        private static bool IsBullet(Thing thing) => thing.Places.Length > 0 && (thing.Is("Projectile") || thing.Is("Shell") || thing.Is("Bullet"));

        private static bool IsWeapon(Thing thing) => thing.Places.Length > 0 && !IsBullet(thing) && (thing.Is("Missile") || thing.Is("Rocket") || thing.Is("Bomb") || thing.Is("Torpedo"));

        /// <summary>Bombs are followed along their way like missiles, since other games' fall differently.</summary>
        private void AddWeapon(Thing thing)
        {
            int owner = Owner(thing, _LAUNCH_RANGE);
            int track = _weapons.Count;
            double last = double.NegativeInfinity;
            for (int i = 0; i < thing.Places.Length; i++)
            {
                double time = thing.Samples[i].Time;
                if (time - last < _WEAPON_STEP && i < thing.Places.Length - 1) continue;
                last = time;
                _weaponSamples.Add(new Recording.WeaponSample(At(time), track, thing.Places[i], thing.Rotations[i]));
            }
            bool ended = EndedEarly(thing);
            Recording.WeaponKind kind = thing.Is("Bomb") ? Recording.WeaponKind.GuidedGroundAttack : Recording.WeaponKind.Guided;
            _weapons.Add(new Recording.WeaponTrack(kind, thing.Text("Name"), owner, At(thing.Start), At(thing.End), ended, thing.Places[^1], 0f, Vector3.Zero, Vector3.Zero, 0f, 0f));
            if (ended) _ends.Add(new WeaponEnd(thing.End, thing.Places[^1], owner));
        }

        private const float _GRAVITY_STEPS = 8f; // Per 1 g.

        /// <summary>Bullets fly with gravity and nothing else here, so a bullet's velocity is the one that takes it from its first place to its last.</summary>
        private List<Recording.Bullet> Bullets()
        {
            var bullets = new List<Recording.Bullet>();
            foreach (Thing thing in _things.Where(IsBullet).OrderBy(t => t.Start))
            {
                double spawn = thing.Start, life = thing.Samples[^1].Time - spawn;
                if (life < 0.01d || spawn < _start || spawn > _end) continue; // Seen only once, it doesn't go anywhere.
                Vector3 from = thing.Places[0], to = thing.Places[^1];

                // How much of gravity it falls with, from the place closest to halfway.
                float scale = 1f;
                int middle = 0;
                for (int i = 1; i < thing.Places.Length - 1; i++)
                    if (Math.Abs(thing.Samples[i].Time - spawn - life / 2d) < Math.Abs(thing.Samples[middle].Time - spawn - life / 2d)) middle = i;
                double t = thing.Samples[middle].Time - spawn;
                if (t > 0.05d && t < life - 0.05d)
                {
                    double off = thing.Places[middle].Y - (from.Y + (to.Y - from.Y) * (t / life));
                    scale = (float)Math.Clamp(2d * off / (t * (t - life)) / _gravity.Y, 0d, 2d);
                    scale = MathF.Round(scale * _GRAVITY_STEPS) / _GRAVITY_STEPS; // The table draws each scale with its own particle system.
                }

                int owner = Owner(thing, _GUN_RANGE);
                Vector3 velocity = (to - from) / (float)life - _gravity * (scale * (float)life / 2f);
                bullets.Add(new Recording.Bullet(At(spawn), At(spawn), At(spawn + life), (uint)bullets.Count + 1, from, velocity, scale, owner, owner));
                _ends.Add(new WeaponEnd(thing.Samples[^1].Time, to, owner));
            }
            return bullets;
        }

        private void AddDecoys(string tag, Recording.EventKind kind)
        {
            foreach (IGrouping<int, Thing> dropped in _things.Where(t => t.Is(tag) && t.Places.Length > 0 && t.Start >= _start && t.Start <= _end).OrderBy(t => t.Start).GroupBy(t => Owner(t, _DECOY_RANGE)))
            {
                if (dropped.Key < 0) continue;
                double time = double.NaN;
                int count = 0;
                foreach (Thing decoy in dropped)
                {
                    if (count > 0 && decoy.Start - time > _DECOY_TOGETHER)
                    {
                        Add(time, kind, dropped.Key, count);
                        count = 0;
                    }
                    if (count++ == 0) time = decoy.Start;
                }
                Add(time, kind, dropped.Key, count);
            }
        }

        private Happening? Said(string kind, Thing life) =>
            file.Events.Find(e => e.Kind == kind && e.Parts.Length > 0 && ObjectId(e.Parts[0]) == life.Id && e.Time >= life.Start - 1e-3 && e.Time <= life.End + 1d);

        /// <summary>A vehicle's pilots, when it was there, and when it was destroyed.</summary>
        private void AddLives(int vehicle)
        {
            List<Thing> lives = _slots[vehicle].Lives;
            bool saysDestroyed = file.Events.Exists(e => e.Kind == "Destroyed"), saysLeft = file.Events.Exists(e => e.Kind == "LeftArea");
            string pilot = FirstPilot(_slots[vehicle]);
            bool destroyed = false;

            for (int i = 0; i < lives.Count; i++)
            {
                Thing life = lives[i];
                if (i == 0 && life.Start > _start + 1e-3) Add(_start, Recording.EventKind.Left, vehicle);
                if (i > 0 || life.Start > _start + 1e-3) Add(life.Start, destroyed ? Recording.EventKind.Respawned : Recording.EventKind.Returned, vehicle);
                destroyed = false;

                foreach (Change change in life.All("Pilot"))
                {
                    string name = Pilot(change.Value);
                    if (name == pilot) continue;
                    pilot = name;
                    Add(change.Time, Recording.EventKind.Pilot, vehicle, -1, name);
                }

                // Out of the fight while it's still there.
                foreach (Change change in life.All("Disabled"))
                {
                    bool disabled = Number(change.Value) >= 0.5d;
                    if (disabled == destroyed) continue;
                    destroyed = disabled;
                    if (disabled) AddDestroyed(change.Time, vehicle, life);
                    else Add(change.Time, Recording.EventKind.Respawned, vehicle);
                }
                if (!destroyed && life.All("Disabled").Count == 0 && Said("Destroyed", life) is Happening said)
                {
                    destroyed = true;
                    AddDestroyed(said.Time, vehicle, life);
                }

                if (destroyed || !EndedEarly(life) && i == lives.Count - 1) continue;
                destroyed = saysLeft ? !saysDestroyed && Said("LeftArea", life) == null : !saysDestroyed && LooksDestroyed(vehicle, life);
                if (destroyed) AddDestroyed(life.End, vehicle, life);
                else Add(life.End, Recording.EventKind.Left, vehicle);
            }
        }

        /// <summary>Most games only remove an aircraft, whether it was shot down or its player left. Debris, a parachute, a hit or no health tell them apart.</summary>
        private bool LooksDestroyed(int vehicle, Thing life)
        {
            if (life.All("Health") is { Count: > 0 } health && Number(health[^1].Value) <= 0d) return true;
            double end = life.End;
            foreach (Thing thing in _things)
            {
                if (thing.Places.Length == 0 || thing.Start > end + 1.5d) continue;
                bool chute = thing.Is("Parachutist"), debris = thing.Is("Shrapnel") || thing.Is("Explosion");
                if (!chute && !debris || thing.Start < end - (chute ? _CHUTE_SECONDS : _DEBRIS_SECONDS)) continue;
                if (Vector3.Distance(PlaceAt(life, thing.Start), thing.Places[0]) < _DEBRIS_RANGE) return true;
            }
            return _ends.Exists(e => e.Owner != vehicle && e.Time > end - _DEBRIS_SECONDS && e.Time < end + 0.5d && Vector3.Distance(PlaceAt(life, e.Time), e.Place) < _KILL_RANGE);
        }

        private void AddDestroyed(double time, int vehicle, Thing life)
        {
            int killer = -1;
            // A message with the two of them says who.
            foreach (Happening message in file.Events)
                if (message.Kind == "Message" && Math.Abs(message.Time - time) < 1d && message.Parts.Length > 2 && ObjectId(message.Parts[0]) == life.Id && ObjectId(message.Parts[1]) is ulong id)
                    killer = _slots.FindIndex(s => s.Has(id));
            if (killer < 0)
            {
                // Or the last weapon that ended at it.
                double last = double.NegativeInfinity;
                foreach (WeaponEnd end in _ends)
                {
                    if (end.Owner < 0 || end.Owner == vehicle || end.Time > time + 0.5d || end.Time < time - _KILL_SECONDS || end.Time < last || end.Time < life.Start) continue;
                    if (Vector3.Distance(PlaceAt(life, end.Time), end.Place) >= _KILL_RANGE) continue;
                    last = end.Time;
                    killer = end.Owner;
                }
            }
            string text = "";
            if (killer >= 0)
                foreach (Change change in _slots[killer].Lives.SelectMany(l => l.All("Pilot")))
                    if (change.Time <= time) text = Pilot(change.Value);
            Add(time, Recording.EventKind.Destroyed, vehicle, killer, text);
        }

        private void AddTakeOffsAndLandings()
        {
            foreach (Happening happening in file.Events)
            {
                if (happening.Kind is not ("TakenOff" or "Landed") || happening.Parts.Length == 0 || happening.Time < _start || happening.Time > _end) continue;
                if (ObjectId(happening.Parts[0]) is not ulong id) continue;
                int vehicle = _slots.FindIndex(s => s.Has(id));
                if (vehicle >= 0) Add(happening.Time, happening.Kind == "TakenOff" ? Recording.EventKind.TakeOff : Recording.EventKind.Landing, vehicle);
            }
        }
    }

    #endregion // BUILDING

    #region PATHS

    /// <summary>The fuel it had when its tanks had the most, in kilograms.</summary>
    private static double FullFuel(Thing thing) => thing.Properties.Where(p => p.Key.StartsWith("FuelWeight")).Sum(p => p.Value.Select(c => Number(c.Value)).Where(double.IsFinite).DefaultIfEmpty(0d).Max());

    /// <summary>The last sample up to a time, or the first.</summary>
    private static int Find(List<Sample> samples, double time)
    {
        int low = 0, high = samples.Count - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (samples[mid].Time <= time) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    /// <summary>Where an object is at a time: on a curve through the samples around it, or a line where they're far apart.</summary>
    private static Vector3 PlaceAt(Thing thing, double time)
    {
        List<Sample> samples = thing.Samples;
        Vector3[] places = thing.Places;
        int i = Find(samples, time);
        if (i + 1 >= samples.Count || time <= samples[i].Time) return places[i];
        double gap = samples[i + 1].Time - samples[i].Time;
        float s = (float)((time - samples[i].Time) / gap);
        Vector3 a = places[i], b = places[i + 1];
        if (gap > _CURVE_GAP) return Vector3.Lerp(a, b, s);
        Vector3 atA = i > 0 ? Slope(i) * (float)gap : b - a, atB = i + 2 < samples.Count ? Slope(i + 1) * (float)gap : b - a;
        float s2 = s * s, s3 = s2 * s;
        return a * (2f * s3 - 3f * s2 + 1f) + atA * (s3 - 2f * s2 + s) + b * (3f * s2 - 2f * s3) + atB * (s3 - s2);

        // Of the parabola through it and the ones next to it.
        Vector3 Slope(int k)
        {
            float before = (float)(samples[k].Time - samples[k - 1].Time), after = (float)(samples[k + 1].Time - samples[k].Time);
            return ((places[k] - places[k - 1]) / before * after + (places[k + 1] - places[k]) / after * before) / (before + after);
        }
    }

    /// <summary>A vehicle's states, read forwards.</summary>
    private sealed class Track(Thing thing, double fullFuel)
    {
        private readonly Level _speed = new(thing.All("TAS")), _health = new(thing.All("Health"));
        private readonly Level[] _fuels = thing.Properties.Where(p => p.Key.StartsWith("FuelWeight")).Select(p => new Level(p.Value)).ToArray();

        public Recording.VehicleState At(double time)
        {
            List<Sample> samples = thing.Samples;
            int i = Find(samples, time);
            Quaternion rotation = thing.Rotations[i];
            if (i + 1 < samples.Count && time > samples[i].Time)
                rotation = Quaternion.Normalize(Quaternion.Slerp(rotation, thing.Rotations[i + 1], (float)((time - samples[i].Time) / (samples[i + 1].Time - samples[i].Time))));

            double speed = _speed.At(time);
            if (!double.IsFinite(speed)) speed = Vector3.Distance(PlaceAt(thing, time - 0.125d), PlaceAt(thing, time + 0.125d)) / 0.25d;
            var telemetry = new float[Recording.TelemetryIndex.Count];
            Array.Fill(telemetry, float.NaN);
            telemetry[Recording.TelemetryIndex.Health] = (float)_health.At(time);
            if (fullFuel > 0d && _fuels.Length > 0) telemetry[Recording.TelemetryIndex.Fuel] = (float)(_fuels.Sum(f => Or(f.At(time), 0d)) / fullFuel);
            return new Recording.VehicleState(PlaceAt(thing, time), rotation, (float)speed, telemetry);
        }
    }

    /// <summary>A number that changes now and then, read forwards.</summary>
    private sealed class Level(List<Change> changes)
    {
        private int _next;
        private double _value = double.NaN;

        public double At(double time)
        {
            for (; _next < changes.Count && changes[_next].Time <= time; _next++) _value = Number(changes[_next].Value);
            return _value;
        }
    }

    #endregion // PATHS
}
