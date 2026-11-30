
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using Xunit;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

public class ConverterTests
{
    /// <summary>
    /// A real export from TV_Recorder in the Unity Editor: two parked SF-1s, one firing two bursts from both guns,
    /// with a 720 m floating origin shift between the bursts. The bullets hit something about 150 m ahead.
    /// </summary>
    private static string[] SampleLog => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"));

    [Fact]
    public void SampleLog_RoundTripsToAcmi()
    {
        LogReader.ReadResult result = LogReader.Read(SampleLog);

        Assert.Empty(result.Incomplete);
        LogReader.LogRecording logRecording = Assert.Single(result.Complete);
        Assert.Equal("20261127T224659Z", logRecording.Id);

        Recording recording = Recording.Parse(logRecording.Payload);
        Assert.Equal(2, recording.Vehicles.Length);
        Assert.Equal(111, recording.Frames.Length);
        Assert.Equal(56, recording.Bullets.Length);
        Assert.Equal(189, recording.Hits.Length);
        Assert.Equal(-9.81f, recording.Gravity.Y, 2);
        Assert.Equal("Bravo 1-1", recording.Vehicles[0].Callsign);
        Assert.Equal(new DateTime(2026, 11, 27, 22, 46, 59, DateTimeKind.Utc), recording.StartUtc);

        // The second burst came after the origin moved, and still starts at the gun instead of 720 m away.
        Assert.All(recording.Bullets, b => Assert.True(Vector3.Distance(b.Position, new Vector3(-2.8f, 1.8f, 982f)) < 5f));

        string acmi = AcmiWriter.Write(recording);
        string[] lines = acmi.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("FileType=text/acmi/tacview", lines[0]);
        Assert.Equal("FileVersion=2.2", lines[1]);
        Assert.Contains("0,ReferenceTime=2026-11-27T22:46:59Z", lines);
        Assert.Contains(lines, l => l.StartsWith("1,T=") && l.Contains(",CallSign=Bravo 1-1,"));

        // Time frames only ever go forward, even with the bullets merged in.
        double[] times = lines.Where(l => l.StartsWith('#')).Select(l => double.Parse(l[1..], CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(times.OrderBy(t => t), times);

        // Every bullet gets its type once and is removed once, after its last position.
        string[] bulletIds = lines.Where(l => l.Contains("Type=Projectile+Bullet")).Select(l => l.Split(',')[0]).ToArray();
        Assert.Equal(56, bulletIds.Distinct().Count());
        foreach (string id in bulletIds)
        {
            int removal = Array.IndexOf(lines, "-" + id);
            int lastPosition = Array.FindLastIndex(lines, l => l.StartsWith(id + ","));
            Assert.True(removal > lastPosition, $"{id} is removed before its last position.");
        }
    }

    [Fact]
    public void WriteZip_HasDataAcmiEntry()
    {
        Recording recording = Recording.Parse(LogReader.Read(SampleLog).Complete[0].Payload);
        string folder = Directory.CreateTempSubdirectory("JetSimTacview").FullName;
        string path = Path.Combine(folder, AcmiWriter.FileName(recording));

        AcmiWriter.WriteZip(recording, path);

        using (ZipArchive zip = ZipFile.OpenRead(path))
        {
            ZipArchiveEntry entry = Assert.Single(zip.Entries);
            Assert.Equal("data.acmi", entry.FullName);
            using var reader = new StreamReader(entry.Open());
            Assert.StartsWith("FileType=text/acmi/tacview\n", reader.ReadToEnd());
        }

        Assert.EndsWith(".zip.acmi", path);
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Reader_SkipsRecordingsWithMissingChunks()
    {
        string[] lines = SampleLog.Where((_, i) => i != 2).ToArray();

        LogReader.ReadResult result = LogReader.Read(lines);

        Assert.Empty(result.Complete);
        Assert.Single(result.Incomplete);
    }

    [Fact]
    public void Reader_IgnoresVRChatLinePrefix()
    {
        string[] lines = SampleLog.Select(l => "2026.11.27 22:00:42 Debug      -  " + l + "\r").ToArray();

        Assert.Single(LogReader.Read(lines).Complete);
    }

    [Fact]
    public void Text_UnescapesWhatTheRecorderEscaped()
    {
        // TV_Utils.EscapeToken turns "50% off, now" into "50%25%20off,%20now".
        string payload = "JSTV 2 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 OBJ 1 50%25%20off,%20now %00 Red A B FRAMES 0 SPAWNS 0 HITS 0 END";

        Recording recording = Recording.Parse(payload);

        Assert.Equal("50% off, now", recording.Vehicles[0].Name);
        Assert.Equal("", recording.Vehicles[0].ObjectType);
        Assert.Equal("50% off\\, now", AcmiWriter.Escape(recording.Vehicles[0].Name));
    }

    [Fact]
    public void Bullet_FallsWithGravity()
    {
        var bullet = new Recording.Bullet(SampleTime: 1f, SpawnTime: 1f, DeathTime: 9f, Id: 4, Position: Vector3.Zero, Velocity: new Vector3(0f, 0f, -1000f), GravityScale: 1f);
        var path = new AcmiWriter.BulletPath { Bullet = bullet, Gravity = new Vector3(0f, -9.81f, 0f), DeathTime = 9f };

        Vector3 position = path.PositionAt(3f);

        Assert.Equal(-2000f, position.Z, 2);
        Assert.Equal(-0.5f * 9.81f * 4f, position.Y, 2);
    }

    [Fact]
    public void Resolve_EndsTheClosestBulletAtAHit_AndDropsRepeats()
    {
        // Two slow bullets side by side, 8 m apart, and a repeated spawn of the first one.
        Recording recording = TestRecording(
            bullets:
            [
                new Recording.Bullet(0f, 0f, 8f, 1, new Vector3(12f, 100f, 0f), new Vector3(0f, 0f, -100f), 0f),
                new Recording.Bullet(0.2f, 0f, 8f, 1, new Vector3(12f, 100f, -20f), new Vector3(0f, 0f, -100f), 0f),
                new Recording.Bullet(0f, 0f, 8f, 2, new Vector3(20f, 100f, 0f), new Vector3(0f, 0f, -100f), 0f),
            ],
            hits:
            [
                new Recording.Hit(1f, new Vector3(19f, 100f, -100f), 10f),
                new Recording.Hit(1.01f, new Vector3(0f, 100f, -3000f), 10f), // Another hit far away, in between the repeats.
                new Recording.Hit(1.02f, new Vector3(19.2f, 100f, -100f), 10f), // A second particle from the same death. Bullet 1 is within 10 m of it, and must not end.
                new Recording.Hit(2f, new Vector3(500f, 100f, -2000f), 10f), // Nothing is near this one.
            ]);

        List<AcmiWriter.BulletPath> paths = AcmiWriter.BulletPath.Resolve(recording);

        Assert.Equal(2, paths.Count);
        Assert.Equal(8d, paths.Single(p => p.Bullet.Id == 1).DeathTime);
        AcmiWriter.BulletPath hit = paths.Single(p => p.Bullet.Id == 2);
        Assert.Equal(1d, hit.DeathTime, 3);
        Assert.Equal(new Vector3(19f, 100f, -100f), hit.HitPosition);
    }

    private static Recording TestRecording(Recording.Bullet[] bullets, Recording.Hit[] hits) => new()
    {
        ReferenceLatitude = 0d,
        ReferenceLongitude = 0d,
        SeaLevel = 0d,
        StartUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Gravity = new Vector3(0f, -9.81f, 0f),
        Vehicles = [],
        Frames = [],
        Bullets = bullets,
        Hits = hits,
        Events = [],
    };

    [Fact]
    public void Events_BecomeTacviewEventsAndPilotChanges()
    {
        // Version 3: two parked jets, then a pilot climbs in, takes off, shoots the other down and lands.
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 2 SF-1 Air+FixedWing Red Bravo%201-1 %00 SF-1 Air+FixedWing Blue Alpha%201-1 Kat "
            + "FRAMES 2 0 0 0 0 0 0 0 1 0 10 0 0 0 0 0 1 0 1 0 0 0 0 0 0 1 0 10 0 0 0 0 0 1 0 "
            + "SPAWNS 0 HITS 0 "
            + "EVENTS 5 0.5 0 0 -1 Mav,%20erick 1 2 0 -1 %00 2 1 1 0 Mav,%20erick 3 3 0 -1 %00 4 0 1 -1 %00 END";

        Recording recording = Recording.Parse(payload);
        string[] lines = AcmiWriter.Write(recording).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(5, recording.Events.Length);
        Assert.Contains(lines, l => l.StartsWith("1,T=") && l.EndsWith(",Pilot=Unoccupied")); // Nobody was in it at the start.
        Assert.Contains("1,Pilot=Mav\\, erick", lines);
        Assert.Contains("0,Event=TakenOff|1|Bravo 1-1 has taken off", lines);
        Assert.Contains("0,Event=Destroyed|2|", lines);
        Assert.Contains("0,Event=Message|2|1|Alpha 1-1 was shot down by Bravo 1-1 (Mav\\, erick)", lines);
        Assert.Contains("0,Event=Landed|1|Bravo 1-1 has landed", lines);

        // The other one's pilot leaves at 4 s.
        Assert.Contains("2,Pilot=Unoccupied", lines);
        Assert.Single(lines, l => l.Contains("Pilot=Mav"));
    }

    [Fact]
    public void FlaresChaffAndHits_AreWritten()
    {
        // Flying along +Z at 100 m/s: two flares at 1 s, a chaff bundle at 2 s, and hits by the other at 1, 1.2 and 5 s.
        static string State(int t) => $"0 1000 {t * 100} 0 0 0 1 100 ";
        string parked = "0 0 0 0 0 0 1 0 ";
        string frames = string.Concat(Enumerable.Range(0, 11).Select(t => $"{t} " + State(t) + parked));
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 2 SF-1 Air+FixedWing Red Bravo%201-1 Kat SF-1 Air+FixedWing Blue Alpha%201-1 Kat "
            + "FRAMES 11 " + frames + "SPAWNS 0 HITS 0 EVENTS 5 1 7 0 2 %00 1 9 0 1 %00 1.2 9 0 1 %00 2 8 0 1 %00 5 9 0 1 %00 END";
        Recording recording = Recording.Parse(payload);

        List<Decoys.Decoy> decoys = Decoys.Find(recording);
        Assert.Equal(3, decoys.Count);
        Assert.Equal(new Vector3(0f, 1000f, 100f), decoys[0].PositionAt(1f));
        // Down and out to either side, slowing from the aircraft's speed, and falling at g / k in the end.
        Vector3 a = decoys[0].PositionAt(3f), b = decoys[1].PositionAt(3f);
        Assert.Equal(-a.X, b.X, 3);
        Assert.True(a.Y < 970f && a.Y > 940f, $"{a.Y}");
        Assert.True(a.Z > 160f && a.Z < 100f + 100f / Decoys.Drag, $"{a.Z}");
        Assert.Equal(-9.81f / Decoys.Drag, decoys[2].PositionAt(12f).Y - decoys[2].PositionAt(11f).Y, 2);

        foreach (string[] lines in new[] { recording, Compact.Decode(Compact.Encode(recording)) }.Select(r => AcmiWriter.Write(r).Split('\n')))
        {
            Assert.Equal(2, lines.Count(l => l.Contains(",Type=Misc+Decoy+Flare,Parent=1,Color=Red")));
            Assert.Single(lines, l => l.Contains(",Type=Misc+Decoy+Chaff,Parent=1,Color=Red"));
            Assert.Equal(3, lines.Count(l => l.StartsWith("-50000000")));
            Assert.Equal(2, lines.Count(l => l == "0,Event=Message|1|2|Alpha 1-1 hit Bravo 1-1"));
        }
    }

    [Fact]
    public void StillVehicle_GetsNoLines_UntilItMoves()
    {
        // Frames at 0 to 4 s. The jet sits still until 2 s, then flies east at 100 m/s.
        string Frame(int time, int x) => $"{time} {x} 0 0 0 0 0 1 {(x == 0 ? 0 : 100)} ";
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 1 SF-1 Air+FixedWing Red Bravo%201-1 %00 "
            + "FRAMES 5 " + Frame(0, 0) + Frame(1, 0) + Frame(2, 0) + Frame(3, -100) + Frame(4, -200)
            + "SPAWNS 0 HITS 0 EVENTS 0 END";

        string[] lines = AcmiWriter.Write(Recording.Parse(payload)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string[] At(string time)
        {
            int start = Array.IndexOf(lines, "#" + time);
            if (start < 0) return [];
            int end = Array.FindIndex(lines, start + 1, l => l.StartsWith('#'));
            return lines[(start + 1)..(end < 0 ? lines.Length : end)].Where(l => l.StartsWith("1,")).ToArray();
        }

        // Nothing at 1 s. At 2 s, the last still frame, its whole transform again, so Tacview holds it there until then.
        Assert.Empty(At("1"));
        string kept = Assert.Single(At("2"));
        Assert.Equal(At("0")[0].Split(',')[1], kept.Split(',')[1]);
        // Moving east only changes its longitude, its native U and the speed; the rest of the transform is left empty.
        // The fields are longitude, latitude, altitude, roll, pitch, yaw, U, V and heading.
        string moved = Assert.Single(At("3"));
        string[] transform = moved.Split(',')[1]["T=".Length..].Split('|');
        Assert.Equal(9, transform.Length);
        for (int i = 0; i < transform.Length; i++)
            if (i == 0 || i == 6) Assert.NotEqual("", transform[i]);
            else Assert.Equal("", transform[i]);
        Assert.Contains(",TAS=100", moved);
        Assert.DoesNotContain("TAS", Assert.Single(At("4")));
    }

    [Fact]
    public void TurnedOffVehicle_LeavesAndComesBack()
    {
        // Frames at 0, 1, 2 and 3 s. Vehicle 0 gets a pilot at 0.5, turns off at 1 and back on at 3. Vehicle 1 starts turned off.
        string frame = "0 0 0 0 0 0 1 100 ";
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 2 SF-1 Air+FixedWing Red Bravo%201-1 %00 SF-1 Air+FixedWing Blue Alpha%201-1 %00 "
            + "FRAMES 4 0 " + frame + frame + "1 " + frame + frame + "2 " + frame + frame + "3 " + frame + frame
            + "SPAWNS 0 HITS 0 "
            + "EVENTS 4 0 4 1 -1 %00 0.5 0 0 -1 Kat 1 4 0 -1 %00 3 5 0 -1 %00 END";

        string[] lines = AcmiWriter.Write(Recording.Parse(payload)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // Vehicle 1 never appears. Vehicle 0 leaves at 1 s, is missing at 2 s, and comes back at 3 s with its properties and the newer pilot.
        Assert.DoesNotContain(lines, l => l.StartsWith("2,"));
        Assert.Contains("0,Event=LeftArea|1|", lines);
        Assert.Contains("-1", lines);
        // With every vehicle gone at 2 s, that frame has no lines at all.
        int left = Array.IndexOf(lines, "-1");
        int frameAt3 = Array.IndexOf(lines, "#3");
        Assert.DoesNotContain("#2", lines);
        Assert.True(left < frameAt3);
        Assert.DoesNotContain(lines.Skip(left).Take(frameAt3 - left), l => l.StartsWith("1,"));
        Assert.Contains(lines.Skip(frameAt3), l => l.StartsWith("1,T=") && l.Contains(",Name=SF-1,") && l.Contains(",Pilot=Kat"));
    }

    [Fact]
    public void Death_FadesThePlane_AndExplodes_UntilItRespawns()
    {
        // Frames each second. Vehicle 0 flies along +Z at 100 m/s, is shot down at 1.5 s and respawns 50 km away at 4 s.
        // The jump alone isn't a respawn; the Respawned event is.
        static string State(float z) => $"0 1000 {z.ToString(CultureInfo.InvariantCulture)} 0 0 0 1 100 ";
        string parked = "0 0 0 0 0 0 1 0 ";
        string frames = "0 " + State(0) + parked + "1 " + State(100) + parked + "2 " + State(200) + parked
            + "3 " + State(300) + parked + "4 " + State(50000) + parked;
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 2 SF-1 Air+FixedWing Red Bravo%201-1 %00 SF-1 Air+FixedWing Blue Alpha%201-1 %00 "
            + "FRAMES 5 " + frames + "SPAWNS 0 HITS 0 EVENTS 2 1.5 1 0 1 %00 4 6 0 -1 %00 END";

        Recording recording = Recording.Parse(payload);
        Deaths.Death death = Assert.Single(Deaths.Infer(recording));
        Assert.Equal(150f, death.Position.Z, 3);
        Assert.Equal(4f, death.RespawnTime);
        Assert.True(death.Respawned);

        string[] lines = AcmiWriter.Write(recording).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string LineAt(string time, string prefix) => lines.Skip(Array.IndexOf(lines, "#" + time) + 1).TakeWhile(l => !l.StartsWith('#')).Single(l => l.StartsWith(prefix));

        // The plane fades over a second, in steps since Tacview doesn't blend Visible, and holds invisible until it respawns.
        string[] planeKeys = lines.Where(l => l.StartsWith("1,Visible")).ToArray();
        Assert.Equal(new[] { "1,Visible=0", "1,Visible=0", "1,Visible=1" }, planeKeys[^3..]);
        Assert.Equal(Enumerable.Range(0, 20).Select(k => "1,Visible=" + (1d - k * 0.05).ToString("0.##", CultureInfo.InvariantCulture)), planeKeys[..^3]);
        Assert.Equal("1,Visible=1", LineAt("1.5", "1,Visible"));
        Assert.Equal("1,Visible=0", LineAt("2.5", "1,Visible"));
        Assert.Equal("1,Visible=0", LineAt("3.99", "1,Visible"));
        Assert.Equal("1,Visible=1", LineAt("4", "1,Visible"));

        // The explosion appears where it died, grows to 60 m while fading, then goes.
        Assert.StartsWith("200000000,T=", LineAt("1.5", "200000000"));
        Assert.Contains(",Type=Misc+Explosion,Radius=0,Visible=1", LineAt("1.5", "200000000"));
        Assert.Equal("200000000,Radius=60,Visible=0", LineAt("3", "200000000,"));
        Assert.Equal("-200000000", LineAt("3", "-200000000"));
        double[] radii = lines.Where(l => l.StartsWith("200000000,")).Select(l => double.Parse(l.Split("Radius=")[1].Split(',')[0], CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(radii.OrderBy(r => r), radii);
        Assert.Equal(31, radii.Length);
        Assert.Equal(31, lines.Count(l => l.StartsWith("200000000,") && l.Contains("Visible=")));
    }

    [Fact]
    public void Version2_StillParses()
    {
        Recording recording = Recording.Parse(LogReader.Read(SampleLog).Complete[0].Payload);

        Assert.Empty(recording.Events);
    }

    // Quaternions and the eulerAngles Unity 2022.3 gave for them.
    [Theory]
    [InlineData(0f, 0f, 0f, 1f, 0f, 0f, 0f)]
    [InlineData(-0.08715574f, 0f, 0f, 0.9961947f, 350f, 0f, 0f)]
    [InlineData(0f, 0f, 0.258819044f, 0.9659258f, 0f, 0f, 30.0000019f)]
    [InlineData(0f, 0.707106769f, 0f, 0.707106769f, 0f, 90f, 0f)]
    [InlineData(0.461653471f, 0.637246847f, -0.51870656f, 0.334269017f, 75.86462f, 192.51059f, 81.60869f)]
    [InlineData(0.285586774f, 0.8494063f, -0.206318825f, 0.3929143f, 35.0939827f, 137.796661f, 23.25334f)]
    [InlineData(0.06069716f, -0.7846261f, -0.615262151f, -0.04615255f, 283.8072f, 180.543625f, 350.726837f)]
    [InlineData(-0.272950232f, 0.734222233f, 0.555139f, 0.279707849f, 284.5603f, 154.6376f, 338.9596f)]
    [InlineData(-0.154773951f, 0.7041765f, 0.6688105f, 0.181309223f, 273.58316f, 129.3644f, 23.12653f)]
    [InlineData(0.223731428f, 0.3297939f, -0.330270618f, 0.8556293f, 36.92039f, 31.4039288f, 328.5096f)]
    [InlineData(0.01778321f, -0.457588166f, 0.807106137f, -0.372661382f, 46.5013275f, 32.4914246f, 243.840088f)]
    [InlineData(0.428782552f, 0.662423968f, 0.135880008f, 0.5990632f, 19.49444f, 105.084206f, 50.8339653f)]
    public void UnityEuler_MatchesUnity(float qx, float qy, float qz, float qw, float ex, float ey, float ez)
    {
        Vector3 euler = FlatWorldProjection.UnityEuler(new Quaternion(qx, qy, qz, qw));

        AssertAngle(ex, euler.X);
        AssertAngle(ey, euler.Y);
        AssertAngle(ez, euler.Z);
    }

    [Fact]
    public void Attitude_UsesTacviewSigns()
    {
        // Unity's identity faces +Z, which is south in the flat world.
        Assert.Equal((0d, 0d, 180d), Round(FlatWorldProjection.Attitude(Quaternion.Identity)));

        // Euler(-10, 0, 0) is nose up in Unity. Tacview wants pitch positive nose up.
        Quaternion noseUp = new(-0.08715574f, 0f, 0f, 0.9961947f);
        Assert.Equal(10d, Round(FlatWorldProjection.Attitude(noseUp)).Pitch);

        // Euler(0, 0, -30) puts the right wing down in Unity. Tacview wants roll positive to the right.
        Quaternion rollRight = new(0f, 0f, -0.258819044f, 0.9659258f);
        Assert.Equal(30d, Round(FlatWorldProjection.Attitude(rollRight)).Roll);

        // Euler(0, 180, 0) faces -Z, which is north.
        Assert.Equal(0d, Round(FlatWorldProjection.Attitude(new Quaternion(0f, 1f, 0f, 0f))).Heading);

        // Euler(0, 270, 0) faces -X, which is east.
        Quaternion east = new(0f, -0.707106769f, 0f, 0.707106769f);
        Assert.Equal(90d, Round(FlatWorldProjection.Attitude(east)).Heading);
    }

    [Fact]
    public void Project_PutsNorthAtMinusZAndEastAtMinusX()
    {
        var projection = new FlatWorldProjection(referenceLatitude: 45d, seaLevel: -10d);

        FlatWorldProjection.Projected north = projection.Project(new Vector3(0f, 990f, -1000f));
        Assert.True(north.Latitude > 0d);
        Assert.Equal(0d, north.Longitude);
        Assert.Equal(1000d, north.Altitude, 3);
        Assert.Equal(1000d, north.North, 3);

        FlatWorldProjection.Projected east = projection.Project(new Vector3(-1000f, 0f, 0f));
        Assert.True(east.Longitude > 0d);
        Assert.Equal(1000d, east.East, 3);

        // 1 km of longitude at 45 degrees is about 0.0127 degrees.
        Assert.Equal(0.0127d, east.Longitude, 4);
    }

    private static void AssertAngle(float expected, float actual)
    {
        double difference = Math.Abs((actual - expected + 540d) % 360d - 180d);
        Assert.True(difference < 0.05d, $"Expected {expected} but got {actual}");
    }

    private static (double Roll, double Pitch, double Heading) Round((double Roll, double Pitch, double Heading) a) =>
        (Math.Round(a.Roll, 3) + 0d, Math.Round(a.Pitch, 3) + 0d, Math.Round(a.Heading, 3) % 360d);
}
