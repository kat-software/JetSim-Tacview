using System.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

public class CompactTests(ITestOutputHelper output)
{
    private static string[] SampleLog => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"));

    private static Recording Sample() => Recording.Parse(LogReader.Read(SampleLog).Complete[0].Payload);

    // Quantizing adds up to half a metre per axis and half a step per quaternion component on top of the tolerances.
    private const float _POSITION_LIMIT = Compact.PositionTolerance + 0.87f;
    private const float _ROTATION_LIMIT = Compact.RotationTolerance + 0.5f;

    [Theory]
    [InlineData(139.7671234)] // Tokyo. Past 107 degrees, the zigzagged value doesn't fit in an int.
    [InlineData(-179.9)]
    [InlineData(180.0)]
    public void Longitude_AnywhereOnEarth(double longitude)
    {
        Recording sample = Sample();
        var moved = new Recording
        {
            ReferenceLatitude = -89.5, ReferenceLongitude = longitude, SeaLevel = sample.SeaLevel, StartUtc = sample.StartUtc, Gravity = sample.Gravity,
            Vehicles = sample.Vehicles, Frames = sample.Frames, Bullets = [], Hits = [], Events = [],
        };
        Recording read = Compact.Decode(Compact.Encode(moved));
        Assert.Equal(longitude, read.ReferenceLongitude, 7);
        Assert.Equal(-89.5, read.ReferenceLatitude, 7);
    }

    [Fact]
    public void SampleLog_RoundTrips()
    {
        Recording recording = Sample();
        byte[] data = Compact.Encode(recording);
        Recording decoded = Compact.Decode(data);
        output.WriteLine($"Sample log: {data.Length} bytes for {recording.Frames.Length} frames, {recording.Bullets.Length} bullets, {recording.Hits.Length} hits.");

        Assert.Equal(recording.Vehicles, decoded.Vehicles);
        Assert.Equal(recording.StartUtc, decoded.StartUtc);
        Assert.Equal(recording.Gravity.Y, decoded.Gravity.Y, 3);
        Assert.Equal(recording.Frames.Length, decoded.Frames.Length);
        AssertFramesClose(recording.Frames, decoded.Frames, 0f);

        // Bullets come back by sample time and then age, numbered, with spawn and death in hundredths of a second, position
        // in 2 m and velocity in 4 m/s.
        Recording.Bullet[] sorted = Compact.WithoutRepeats(recording.Bullets.OrderBy(b => b.SampleTime).ToArray())
            .OrderBy(b => MathF.Round(b.SampleTime * 1000f)).ThenBy(b => MathF.Round((b.SampleTime - b.SpawnTime) * 100f)).ToArray();
        Assert.Equal(sorted.Length, decoded.Bullets.Length);
        for (int i = 0; i < sorted.Length; i++)
        {
            Assert.True(Math.Abs(sorted[i].SampleTime - decoded.Bullets[i].SampleTime) < 0.00051f);
            Assert.True(Math.Abs(sorted[i].SpawnTime - decoded.Bullets[i].SpawnTime) < 0.0056f);
            Assert.True(Math.Abs(sorted[i].DeathTime - decoded.Bullets[i].DeathTime) < 0.0106f);
            Assert.Equal((uint)i, decoded.Bullets[i].Id);
            Assert.True(Vector3.Distance(sorted[i].Position, decoded.Bullets[i].Position) < 1.74f);
            Assert.True(Vector3.Distance(sorted[i].Velocity, decoded.Bullets[i].Velocity) < 3.47f);
        }
        Assert.Equal(recording.Hits.Length, decoded.Hits.Length);
        Assert.Equal(recording.Events.Length, decoded.Events.Length);

        // The ACMI from the compact recording has the same kinds of objects as the original's. Bullet IDs are their order now.
        string[] Objects(Recording r) => AcmiWriter.Write(r).Split('\n').Where(l => l.Contains(",Type=")).Select(l => l.Split(",Type=")[1].Split(',')[0]).Order().ToArray();
        Assert.Equal(Objects(recording), Objects(decoded));
    }

    [Fact]
    public void Dogfight_StaysWithinTolerance_AndIsSmall()
    {
        Recording recording = Dogfight(jets: 4, seconds: 600, seed: 4191);
        byte[] data = Compact.Encode(recording);
        Recording decoded = Compact.Decode(data);
        output.WriteLine($"Dogfight, 4 jets, 10 minutes: {data.Length / 1000f:F1} KB.");

        Assert.Equal(recording.Frames.Length, decoded.Frames.Length);
        AssertFramesClose(recording.Frames, decoded.Frames, 0f);
        Assert.True(data.Length < 40_000, $"{data.Length} bytes");
    }

    [Fact]
    public void BothCoders_DecodeTheSame()
    {
        Recording recording = Dogfight(jets: 4, seconds: 120, seed: 12);
        byte[] range = Compact.Encode(recording);
        byte[] huffman = Compact.Encode(recording, coder: Compact.Coder.Huffman);
        output.WriteLine($"Dogfight, 4 jets, 2 minutes: range coder {range.Length} bytes, Huffman {huffman.Length} bytes.");

        Assert.Equal(Compact.Coder.Range, Compact.CoderOf(range));
        Assert.Equal(Compact.Coder.Huffman, Compact.CoderOf(huffman));
        Recording a = Compact.Decode(range), b = Compact.Decode(huffman);
        Assert.Equal(a.Frames.Length, b.Frames.Length);
        for (int f = 0; f < a.Frames.Length; f++)
            for (int v = 0; v < a.Vehicles.Length; v++)
            {
                // A record compares its array by reference, so the telemetry is compared by itself.
                Assert.Equal(a.Frames[f].States[v] with { Telemetry = null }, b.Frames[f].States[v] with { Telemetry = null });
                Assert.Equal(a.Frames[f].States[v].Telemetry, b.Frames[f].States[v].Telemetry);
            }
        Assert.True(huffman.Length > range.Length);
    }

    [Fact]
    public void Version2_StillDecodes()
    {
        Recording recording = Sample();
        byte[] old = CompactV2.Encode(recording);
        Recording viaNew = Compact.Decode(old), viaOld = CompactV2.Decode(old);
        Assert.Equal(viaOld.Frames.Length, viaNew.Frames.Length);
        Assert.Equal(viaOld.Bullets, viaNew.Bullets);
        Assert.Equal(viaOld.RecordedBy, Compact.Peek(old).RecordedBy);
    }

    [Fact]
    public void Version3_IsSmallerThanVersion2()
    {
        Recording recording = Dogfight(jets: 4, seconds: 600, seed: 4191);
        int v2 = CompactV2.Encode(recording).Length, v3 = Compact.Encode(recording).Length;
        output.WriteLine($"Dogfight, 4 jets, 10 minutes: version 2 {v2} bytes, version 3 {v3} bytes.");
        Assert.True(v3 < v2 * 0.65, $"{v3} against {v2}");
    }

    [Fact]
    public void SineTable_MatchesSine()
    {
        for (int k = -600; k < 1200; k++)
        {
            Assert.True(Math.Abs(CompactCoding.Sine(k) - 16384 * Math.Sin(2 * Math.PI * k / 512)) <= 0.5, $"step {k}");
            Assert.True(Math.Abs(CompactCoding.Cosine(k) - 16384 * Math.Cos(2 * Math.PI * k / 512)) <= 0.5, $"step {k}");
        }
    }

    [Fact]
    public void ParkedDogfight_IsSmall()
    {
        // The same 10-minute dogfight of 4 jets, but each sits still where it starts for the first 5 minutes.
        Recording flying = Dogfight(jets: 4, seconds: 600, seed: 4191);
        var frames = flying.Frames.Select((f, i) => i < flying.Frames.Length / 2
            ? f with { States = flying.Frames[flying.Frames.Length / 2].States.Select(x => x with { TrueAirSpeed = 0f }).ToArray() }
            : f).ToArray();
        Recording parked = new()
        {
            ReferenceLatitude = flying.ReferenceLatitude, ReferenceLongitude = flying.ReferenceLongitude, SeaLevel = flying.SeaLevel,
            StartUtc = flying.StartUtc, Gravity = flying.Gravity, Vehicles = flying.Vehicles, Frames = frames, Bullets = [], Hits = [], Events = [],
        };
        byte[] data = Compact.Encode(parked);
        output.WriteLine($"Dogfight, 4 jets, parked for the first 5 of 10 minutes: {data.Length / 1000f:F1} KB.");
        AssertFramesClose(parked.Frames, Compact.Decode(data).Frames, 0f);
    }

    [Fact]
    public void Trim_StartsAtTheFirstKeptFrame_AndKeepsTheStartingState()
    {
        Recording recording = Dogfight(jets: 3, seconds: 60, seed: 1);
        recording = With(recording, [
            new Recording.VehicleEvent(5f, Recording.EventKind.Pilot, 0, -1, "Later pilot"),
            new Recording.VehicleEvent(8f, Recording.EventKind.Left, 1, -1, ""),
            new Recording.VehicleEvent(9f, Recording.EventKind.Destroyed, 2, 0, "Later pilot"),
            new Recording.VehicleEvent(12f, Recording.EventKind.TakeOff, 0, -1, ""),
            new Recording.VehicleEvent(30f, Recording.EventKind.Respawned, 2, -1, ""),
            new Recording.VehicleEvent(50f, Recording.EventKind.Landing, 0, -1, ""),
        ]);

        // From 10.1 s: the frame at 10 s is the first kept, so times start there.
        Recording decoded = Compact.Decode(Compact.Encode(recording, 10.1f, 40f));
        Assert.Equal(0f, decoded.Frames[0].Time);
        Assert.Equal(recording.StartUtc.AddSeconds(10), decoded.StartUtc);
        Assert.Equal(30f, decoded.Frames[^1].Time, 2);
        Assert.Equal("Later pilot", decoded.Vehicles[0].Pilot);

        // Vehicle 1 has left, vehicle 2 is still destroyed from before the start, and the landing is out of range.
        Assert.Contains(decoded.Events, e => e is { Kind: Recording.EventKind.Left, Vehicle: 1, Time: 0f });
        Assert.Contains(decoded.Events, e => e.Kind == Recording.EventKind.Destroyed && e.Vehicle == 2 && Math.Abs(e.Time + 1f) < 0.001f);
        Assert.Contains(decoded.Events, e => e.Kind == Recording.EventKind.TakeOff && Math.Abs(e.Time - 2f) < 0.001f);
        Assert.Contains(decoded.Events, e => e.Kind == Recording.EventKind.Respawned && Math.Abs(e.Time - 20f) < 0.001f);
        Assert.DoesNotContain(decoded.Events, e => e.Kind == Recording.EventKind.Landing);

        Recording.Frame[] original = recording.Frames.SkipWhile(f => f.Time < 10f).TakeWhile(f => f.Time <= 40f).ToArray();
        AssertFramesClose(original, decoded.Frames, 10f);
    }

    [Fact]
    public void Header_SaysWhoRecordedIt_AndHowLong()
    {
        Recording recording = Dogfight(jets: 2, seconds: 60, seed: 7);
        recording = new Recording
        {
            ReferenceLatitude = recording.ReferenceLatitude, ReferenceLongitude = recording.ReferenceLongitude, SeaLevel = recording.SeaLevel,
            StartUtc = recording.StartUtc, Gravity = recording.Gravity, RecordedBy = "Kat, the pilot", Vehicles = recording.Vehicles,
            Frames = recording.Frames, Bullets = [], Hits = [], Events = [],
        };
        byte[] data = Compact.Encode(recording, 10.1f, 40f);

        Compact.Summary summary = Compact.Peek(data);
        Assert.Equal(recording.StartUtc.AddSeconds(10), summary.StartUtc);
        Assert.Equal(30f, summary.Length, 2);
        Assert.Equal("Kat, the pilot", summary.RecordedBy);
        Assert.Equal("Kat, the pilot", Compact.Decode(data).RecordedBy);
        Assert.Contains("0,Author=Kat\\, the pilot", AcmiWriter.Write(Compact.Decode(data)).Split('\n'));
    }

    [Fact]
    public void Version1_StillDecodes()
    {
        // From the Udon writer before version 2: 16 vehicles over 13 frames.
        byte[] data = Convert.FromBase64String(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "CompactV1.txt")).Trim());
        Recording decoded = Compact.Decode(data);
        Assert.Equal(16, decoded.Vehicles.Length);
        Assert.Equal(13, decoded.Frames.Length);
        Assert.Equal("", decoded.RecordedBy);
        Assert.Equal(0f, Compact.Peek(data).Length);
    }

    [Fact]
    public void LogExport_OfACompactRecording_ReadsBack()
    {
        Recording recording = Sample();
        string base64 = Convert.ToBase64String(Compact.Encode(recording));
        // Split like the recorder does, over chunk lines with the pieces as tokens.
        string[] pieces = Enumerable.Range(0, (base64.Length + 999) / 1000).Select(i => base64.Substring(i * 1000, Math.Min(1000, base64.Length - i * 1000))).ToArray();
        string[] lines = pieces.Select((p, i) => $"[JetSimTacview] 20261127T224659Z {i + 1}/{pieces.Length} " + (i == 0 ? "JSTVC 1 " : "") + p).ToArray();

        LogReader.LogRecording logRecording = Assert.Single(LogReader.Read(lines).Complete);
        Recording read = Recording.FromLog(logRecording.Payload);
        Assert.Equal(recording.Frames.Length, read.Frames.Length);
        Assert.Equal(recording.Vehicles, read.Vehicles);

        // The file to host for a URL is the logged bytes as they are, and a text export has none.
        Assert.Equal(Compact.Encode(recording), Recording.CompactFromLog(logRecording.Payload));
        Assert.Null(Recording.CompactFromLog(LogReader.Read(SampleLog).Complete[0].Payload));
    }

    [Fact]
    public void TextExport_WithATrim_IsCutToIt()
    {
        string payload = LogReader.Read(SampleLog).Complete[0].Payload;
        Recording whole = Recording.Parse(payload);
        // Version 4 ends with the part to keep.
        string trimmed = payload.Replace("JSTV 2 ", "JSTV 4 ").Replace(" END", " EVENTS 0 TRIM 10 20 END");
        Recording cut = Recording.Parse(trimmed);
        Assert.Equal(0f, cut.Frames[0].Time);
        Assert.True(cut.Frames[^1].Time >= 10f - 0.001f && cut.Frames[^1].Time <= 10.6f, $"{cut.Frames[^1].Time}");
        float shift = whole.Frames.Last(f => f.Time <= 10f).Time;
        Assert.Equal(whole.StartUtc.AddSeconds(shift), cut.StartUtc);
    }

    [Fact]
    public void Acmi_OfARecordingTrimmedAfterADeath_HasNothingBeforeZero()
    {
        Recording recording = Dogfight(jets: 2, seconds: 20, seed: 3);
        recording = With(recording, [new Recording.VehicleEvent(4.5f, Recording.EventKind.Destroyed, 1, 0, "")]);
        Recording cut = recording.Trimmed(5f, 15f);
        Assert.Contains(cut.Events, e => e.Kind == Recording.EventKind.Destroyed && e.Time < 0f);

        string[] lines = AcmiWriter.Write(cut).Split('\n');
        Assert.DoesNotContain(lines, l => l.StartsWith("#-"));
        Assert.DoesNotContain(lines, l => l.StartsWith("0,Event=Destroyed"));
        // Half a second into the fade at the start.
        Assert.Contains("2,Visible=0.5", lines);
    }

    [Fact]
    public void Weapons_RoundTrip_WithMissileSamplesThinned()
    {
        // A missile at 800 m/s: a second straight, then weaving 25 g turns for 9 s, sampled 10 times a second.
        var samples = new List<Recording.WeaponSample>();
        Vector3 position = new(0f, 3000f, 0f), heading = Vector3.UnitZ;
        const float speed = 800f, dt = 0.01f;
        for (int step = 0; step <= 1000; step++)
        {
            float time = 5f + step * dt;
            if (step % 10 == 0)
                samples.Add(new Recording.WeaponSample(time, 0, position, Weapons.LookRotation(heading, Vector3.UnitY)));
            float turn = step < 100 ? 0f : 25f * 9.81f / speed * MathF.Sign(MathF.Sin(step * dt * 1.5f));
            heading = Vector3.Normalize(Vector3.Transform(heading, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * dt)));
            position += heading * speed * dt;
        }

        Recording recording = Dogfight(jets: 1, seconds: 30, seed: 7);
        recording = new Recording
        {
            ReferenceLatitude = recording.ReferenceLatitude, ReferenceLongitude = recording.ReferenceLongitude, SeaLevel = recording.SeaLevel,
            StartUtc = recording.StartUtc, Gravity = recording.Gravity, Vehicles = recording.Vehicles, Frames = recording.Frames,
            Bullets = [], Hits = [], Events = [],
            Weapons =
            [
                new Recording.WeaponTrack(Recording.WeaponKind.Guided, "AIM-120", 0, 5f, 15f, true, position, 0f, Vector3.Zero, Vector3.Zero, 0f, 0f),
                new Recording.WeaponTrack(Recording.WeaponKind.Bomb, "Mk-82", 0, 20f, 28.4f, true, new Vector3(1900f, 0f, 30f),
                    20.02f, new Vector3(100f, 2500f, 30f), new Vector3(240.3f, -1.2f, 0f), 0.1f, 1f / 90f),
            ],
            WeaponSamples = samples.ToArray(),
        };

        byte[] withWeapons = Compact.Encode(recording);
        byte[] without = Compact.Encode(new Recording
        {
            ReferenceLatitude = recording.ReferenceLatitude, ReferenceLongitude = recording.ReferenceLongitude, SeaLevel = recording.SeaLevel,
            StartUtc = recording.StartUtc, Gravity = recording.Gravity, Vehicles = recording.Vehicles, Frames = recording.Frames,
            Bullets = [], Hits = [], Events = [],
        });
        Recording decoded = Compact.Decode(withWeapons);
        output.WriteLine($"A 10 s missile ({samples.Count} samples) and a bomb add {withWeapons.Length - without.Length} bytes.");

        Assert.Equal(2, decoded.Weapons.Length);
        Recording.WeaponTrack missile = decoded.Weapons[0], bomb = decoded.Weapons[1];
        Assert.Equal("AIM-120", missile.Name);
        Assert.Equal(5f, missile.Start, 2);
        Assert.Equal(15f, missile.End, 2);
        Assert.True(missile.Exploded);
        Recording.WeaponSample[] back = decoded.WeaponSamples.Where(x => x.Track == 0).ToArray();
        Assert.Equal(samples.Count, back.Length);
        float worstPosition = 0f, worstRotation = 0f;
        for (int i = 0; i < samples.Count; i++)
        {
            worstPosition = Math.Max(worstPosition, Vector3.Distance(samples[i].Position, back[i].Position));
            float dot = Math.Min(1f, MathF.Abs(Quaternion.Dot(samples[i].Rotation, back[i].Rotation)));
            worstRotation = Math.Max(worstRotation, 2f * MathF.Acos(dot) * 180f / MathF.PI);
        }
        output.WriteLine($"Missile worst error: {worstPosition:F2} m, {worstRotation:F2} deg.");
        Assert.True(worstPosition <= _POSITION_LIMIT, $"{worstPosition:F2} m");
        Assert.True(worstRotation <= _ROTATION_LIMIT, $"{worstRotation:F2} deg");

        Assert.Equal(Recording.WeaponKind.Bomb, bomb.Kind);
        Assert.Equal(20.02f, bomb.ReleaseTime, 2);
        Assert.True(Vector3.Distance(bomb.ReleaseVelocity, new Vector3(240.3f, -1.2f, 0f)) < 0.06f);
        Assert.Equal(0.1f, bomb.Drag, 5);
        Assert.Equal(1f / 90f, bomb.FixedStep, 6);
    }

    [Fact]
    public void Repeats_AreDropped_AndOnlyRepeats()
    {
        Recording.Bullet Bullet(float sample, float spawn, uint id) => new(sample, spawn, spawn + 2f, id, Vector3.Zero, Vector3.UnitZ * 1000f, 1f);
        Recording.Bullet[] bullets =
        [
            Bullet(1.0f, 0.95f, 7),
            Bullet(1.2f, 0.95f, 7), // The same bullet, found again by the next check.
            Bullet(1.2f, 1.15f, 8),
            Bullet(3.5f, 3.45f, 7), // Same seed, but seconds later, so another bullet.
        ];
        Assert.Equal([0.95f, 1.15f, 3.45f], Compact.WithoutRepeats(bullets).Select(b => b.SpawnTime));
    }

    [Fact]
    public void BitStream_RoundTripsEveryKindOfValue()
    {
        var w = new CompactV2.BitWriter();
        int[] values = [0, 1, -1, 1000, -1000, int.MaxValue / 2, int.MinValue / 2, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17];
        w.UInt(0);
        w.UInt(127);
        w.UInt(128);
        w.UInt(int.MaxValue);
        w.Int(-12345);
        w.Text("｜KitKat｜");
        w.Channel(values, values.Length);
        w.PredictedChannel(values, values.Length);
        w.DeltaChannel(values, values.Length);

        var r = new CompactV2.BitReader(w.ToArray());
        Assert.Equal(0, r.UInt());
        Assert.Equal(127, r.UInt());
        Assert.Equal(128, r.UInt());
        Assert.Equal(int.MaxValue, r.UInt());
        Assert.Equal(-12345, r.Int());
        Assert.Equal("｜KitKat｜", r.Text());
        Assert.Equal(values, r.Channel(values.Length));
        Assert.Equal(values, r.PredictedChannel(values.Length));
        Assert.Equal(values, r.DeltaChannel(values.Length));
    }

    private void AssertFramesClose(Recording.Frame[] original, Recording.Frame[] decoded, float timeShift)
    {
        Assert.Equal(original.Length, decoded.Length);
        float worstPosition = 0f, worstRotation = 0f;
        for (int f = 0; f < original.Length; f++)
        {
            Assert.True(Math.Abs(original[f].Time - timeShift - decoded[f].Time) < 0.0051f, $"frame {f} at {decoded[f].Time}");
            for (int v = 0; v < original[f].States.Length; v++)
            {
                Recording.VehicleState a = original[f].States[v], b = decoded[f].States[v];
                worstPosition = Math.Max(worstPosition, Vector3.Distance(a.Position, b.Position));
                float dot = Math.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a.Rotation), b.Rotation)));
                worstRotation = Math.Max(worstRotation, 2f * MathF.Acos(dot) * 180f / MathF.PI);
            }
        }
        output.WriteLine($"Worst error: {worstPosition:F2} m, {worstRotation:F2} deg.");
        Assert.True(worstPosition <= _POSITION_LIMIT, $"{worstPosition:F2} m");
        Assert.True(worstRotation <= _ROTATION_LIMIT, $"{worstRotation:F2} deg");
    }

    private static Recording With(Recording recording, Recording.VehicleEvent[] events) => new()
    {
        ReferenceLatitude = recording.ReferenceLatitude,
        ReferenceLongitude = recording.ReferenceLongitude,
        SeaLevel = recording.SeaLevel,
        StartUtc = recording.StartUtc,
        Gravity = recording.Gravity,
        Vehicles = recording.Vehicles,
        Frames = recording.Frames,
        Bullets = recording.Bullets,
        Hits = recording.Hits,
        Events = events,
    };

    /// <summary>
    /// Jets wandering through turns, rolls and speed changes, simulated at 50 Hz and sampled 4 times a second, with
    /// 0.3 m of noise per sample to stand in for network smoothing. The same model as the plan's size estimates.
    /// </summary>
    private static Recording Dogfight(int jets, int seconds, int seed)
    {
        var random = new Random(seed);
        float Gauss() => (float)(Math.Sqrt(-2.0 * Math.Log(1.0 - random.NextDouble())) * Math.Cos(2.0 * Math.PI * random.NextDouble()));
        const int rate = 4, steps = 48;
        int samples = seconds * rate;
        var states = new Recording.VehicleState[samples, jets];
        for (int j = 0; j < jets; j++)
        {
            var position = new Vector3(random.Next(-3000, 3000), random.Next(1500, 5000), random.Next(-3000, 3000));
            Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(random.NextDouble() * 6.28));
            float speed = 220f;
            var rates = new float[3];
            (float limit, float wander)[] axes = [(0.35f, 0.6f), (0.08f, 0.15f), (1.5f, 2.5f)];
            const float dt = 1f / steps;
            for (int step = 0; step < seconds * steps; step++)
            {
                for (int i = 0; i < 3; i++)
                {
                    rates[i] += Gauss() * axes[i].wander * dt;
                    rates[i] -= rates[i] * 0.4f * dt;
                    rates[i] = Math.Clamp(rates[i], -axes[i].limit, axes[i].limit);
                }
                speed = Math.Clamp(speed + Gauss() * 15f * dt, 120f, 300f);
                rotation = Quaternion.Normalize(rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, rates[0] * dt));
                rotation = Quaternion.Normalize(rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, rates[1] * dt));
                rotation = Quaternion.Normalize(rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rates[2] * dt));
                position += Vector3.Transform(Vector3.UnitZ, rotation) * speed * dt;
                if (position.Y < 300f) rates[0] = -0.3f;
                if (step % (steps / rate) == 0)
                    states[step / (steps / rate), j] = new Recording.VehicleState(position + new Vector3(Gauss(), Gauss(), Gauss()) * 0.3f, rotation, speed);
            }
        }

        var frames = new Recording.Frame[samples];
        for (int f = 0; f < samples; f++)
        {
            var frameStates = new Recording.VehicleState[jets];
            for (int j = 0; j < jets; j++) frameStates[j] = states[f, j];
            frames[f] = new Recording.Frame(f / (float)rate, frameStates);
        }

        return new Recording
        {
            ReferenceLatitude = 69.65,
            ReferenceLongitude = 18.96,
            SeaLevel = -10,
            StartUtc = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc),
            Gravity = new Vector3(0f, -9.81f, 0f),
            Vehicles = Enumerable.Range(0, jets).Select(j => new Recording.Vehicle("F-16C", "Air+FixedWing", "Blue", $"Viper 1-{j + 1}", $"Pilot {j}")).ToArray(),
            Frames = frames,
            Bullets = [],
            Hits = [],
            Events = [],
        };
    }
}
