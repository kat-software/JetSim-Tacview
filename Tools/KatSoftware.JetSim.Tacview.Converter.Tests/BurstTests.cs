using System.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

public class BurstTests(ITestOutputHelper output)
{
    private static readonly Vector3 _gravity = new(0f, -9.81f, 0f);

    /// <summary>A jet in a climbing 3 g turn, one in level flight, and guns: a tilted one, two on the wings, a sweeping turret and one on the ground.</summary>
    private static Recording Shooting()
    {
        var frames = new Recording.Frame[81];
        (Vector3, Quaternion, Vector3) Flight(int vehicle, float t)
        {
            if (vehicle == 1) return (new Vector3(500f, 800f, 150f * t), Quaternion.Identity, new Vector3(0f, 0f, 150f));
            const float rate = 0.12f, speed = 250f, radius = speed / rate;
            float heading = rate * t;
            Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -1.2f);
            return (new Vector3(radius * (1f - MathF.Cos(heading)), 1500f + 20f * t, radius * MathF.Sin(heading)), rotation,
                new Vector3(speed * MathF.Sin(heading), 20f, speed * MathF.Cos(heading)));
        }
        for (int f = 0; f < frames.Length; f++)
            frames[f] = new Recording.Frame(f / 4f, Enumerable.Range(0, 2).Select(v => Flight(v, f / 4f)).Select(x => new Recording.VehicleState(x.Item1, x.Item2, x.Item3.Length())).ToArray());

        var bullets = new List<Recording.Bullet>();
        var random = new Random(4191);
        float Noise() => (float)(random.NextDouble() * 2 - 1) * 2f;
        void Fire(int gun, int vehicle, Vector3 offset, Func<float, Vector3> direction, float start, float end, float interval, float life)
        {
            for (float t = start; t <= end + 0.0001f; t += interval)
            {
                (Vector3 p, Quaternion q, Vector3 v) = vehicle < 0 ? (Vector3.Zero, Quaternion.Identity, Vector3.Zero) : Flight(vehicle, t);
                Vector3 velocity = v + Vector3.Transform(Vector3.Normalize(direction(t - start)) * 1000f + new Vector3(Noise(), Noise(), Noise()), q);
                Vector3 at = p + Vector3.Transform(offset, q);
                // Found at a later check, like the particle source does.
                float sample = MathF.Floor(t / 0.2f + 1f) * 0.2f, age = sample - t;
                bullets.Add(new Recording.Bullet(sample, t, t + life, (uint)bullets.Count, at + velocity * age + 0.5f * _gravity * age * age, velocity + _gravity * age, 1f, vehicle, gun));
            }
        }
        Fire(0, 0, new Vector3(0.5f, 0.3f, 5f), _ => new Vector3(0f, MathF.Sin(0.035f), MathF.Cos(0.035f)), 2f, 3.5f, 0.04f, 3f); // 2 degrees up.
        Fire(0, 0, new Vector3(0.5f, 0.3f, 5f), _ => new Vector3(0f, MathF.Sin(0.035f), MathF.Cos(0.035f)), 9f, 10f, 0.04f, 3f);
        Fire(1, 1, new Vector3(-4f, 0f, 1f), _ => new Vector3(0.01f, 0f, 1f), 4f, 6f, 0.05f, 2f);
        Fire(2, 1, new Vector3(4f, 0f, 1f), _ => new Vector3(-0.01f, 0f, 1f), 4f, 6f, 0.05f, 2f);
        Fire(3, 1, new Vector3(0f, 2f, -3f), t => new Vector3(MathF.Sin(3f + t), 0.5f, MathF.Cos(3f + t)), 8f, 10f, 0.05f, 1.5f); // Sweeps past straight behind.
        Fire(4, -1, new Vector3(100f, 10f, 300f), _ => new Vector3(1f, 1f, 0f), 12f, 13f, 0.1f, 4f);

        return new Recording
        {
            ReferenceLatitude = 0, ReferenceLongitude = 0, SeaLevel = 0, StartUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), Gravity = _gravity,
            Vehicles = [new("F-16C", "Air+FixedWing", "Blue", "Viper", "Kat"), new("B-17G", "Air+FixedWing", "Red", "Fort", "")],
            Frames = frames, Bullets = bullets.OrderBy(b => b.SampleTime).ToArray(), Hits = [], Events = [],
        };
    }

    [Theory]
    [InlineData(Compact.Coder.Range)]
    [InlineData(Compact.Coder.Huffman)]
    public void Bursts_RebuildBulletsThatLookTheSame(Compact.Coder coder)
    {
        Recording recording = Shooting();
        byte[] all = Compact.Encode(recording, coder: coder), bursts = Compact.Encode(recording, coder: coder, detail: Compact.BulletDetail.Bursts);
        Recording decoded = Compact.Decode(bursts);
        output.WriteLine($"{recording.Bullets.Length} bullets: {all.Length} bytes with every one, {bursts.Length} as bursts");

        Assert.Equal(Recording.Quality.CompactBursts, decoded.Source);
        Assert.Equal(Recording.Quality.Compact, Compact.Decode(all).Source);
        Assert.True(bursts.Length < all.Length);
        Assert.Equal(recording.Bullets.Length, decoded.Bullets.Length);

        foreach (IGrouping<int, Recording.Bullet> gun in recording.Bullets.GroupBy(b => b.Gun))
        {
            Recording.Bullet[] real = gun.OrderBy(b => b.SpawnTime).ToArray(), made = decoded.Bullets.Where(b => b.Gun == gun.Key).OrderBy(b => b.SpawnTime).ToArray();
            Assert.Equal(real.Length, made.Length);
            Assert.All(made, b => Assert.Equal(real[0].Vehicle, b.Vehicle));
            float worstTime = 0f, worstAngle = 0f, worstPlace = 0f, worstLife = 0f;
            for (int i = 0; i < real.Length; i++)
            {
                float age = real[i].SampleTime - real[i].SpawnTime;
                Vector3 velocity = real[i].Velocity - _gravity * age, spawn = real[i].Position - velocity * age - 0.5f * _gravity * age * age;
                worstTime = Math.Max(worstTime, Math.Abs(real[i].SpawnTime - made[i].SpawnTime));
                worstLife = Math.Max(worstLife, Math.Abs(real[i].DeathTime - real[i].SpawnTime - (made[i].DeathTime - made[i].SpawnTime)));
                worstAngle = Math.Max(worstAngle, MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(velocity), Vector3.Normalize(made[i].Velocity)), -1f, 1f)) * 180f / MathF.PI);
                worstPlace = Math.Max(worstPlace, Vector3.Distance(spawn, made[i].Position));
            }
            output.WriteLine($"Gun {gun.Key}: {real.Length} bullets, worst {worstTime * 1000f:F0} ms, {worstAngle:F2} degrees, {worstPlace:F1} m, life {worstLife * 1000f:F0} ms");
            Assert.True(worstTime < 0.02f);
            Assert.True(worstLife < 0.02f);
            Assert.True(worstAngle < 1f);
            Assert.True(worstPlace < 5f);
        }
    }

    [Fact]
    public void Bursts_AreSplitByGunAndGap_AndAFixedGunHasOneAim()
    {
        Recording recording = Shooting();
        (CompactBursts.Gun[] guns, CompactBursts.Burst[] bursts) = CompactBursts.Build(recording.Frames, recording.Bullets, recording.Gravity, 0f, 20f);

        Assert.Equal(5, guns.Length);
        Assert.Equal(6, bursts.Length);
        Assert.Equal(new[] { 0, 1, 1, 1, -1 }, guns.Select(g => g.Vehicle));
        Assert.All(bursts.Where(b => b.Gun != 3), b => Assert.Single(b.Aims));
        Assert.True(bursts.Single(b => b.Gun == 3).Aims.Length > 1);
        // 2 degrees up is 11 steps, and up is negative pitch, like the rotations.
        Assert.All(bursts.Where(b => b.Gun == 0), b => Assert.InRange(b.Aims[0].Pitch, -16, -6));
        Assert.Equal((-40, 0, 10), (guns[1].X, guns[1].Y, guns[1].Z));
        Assert.InRange(guns[0].Speed, 985, 1015);
    }

    [Fact]
    public void Bursts_Trim()
    {
        Recording decoded = Compact.Decode(Compact.Encode(Shooting(), 5f, 9.5f, detail: Compact.BulletDetail.Bursts));
        // Times start at 5 s: the wing guns' second half, the turret to 9.5 s, and the tilted gun's second burst to 9.5 s.
        Assert.Equal([0, 1, 2, 3], decoded.Bullets.Select(b => b.Gun).Distinct().Order().Select(g => g));
        Assert.All(decoded.Bullets, b => Assert.InRange(b.SpawnTime, -0.011f, 4.511f));
    }

    [Fact]
    public void Bursts_NeedGuns()
    {
        Recording old = Recording.Parse(LogReader.Read(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"))).Complete[0].Payload);
        Recording decoded = Compact.Decode(Compact.Encode(old, detail: Compact.BulletDetail.Bursts));
        Assert.Equal(Recording.Quality.Compact, decoded.Source);
        Assert.Equal(56, decoded.Bullets.Length);
    }

    [Fact]
    public void Version3_StillDecodes()
    {
        // From this converter before version 4: the same recording with each coder.
        string[] files = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "CompactV3.txt"));
        Recording range = Compact.Decode(Convert.FromBase64String(files[0])), huffman = Compact.Decode(Convert.FromBase64String(files[1]));
        foreach (Recording r in new[] { range, huffman })
        {
            Assert.Equal((16, 13, 3, 2, 2), (r.Vehicles.Length, r.Frames.Length, r.Bullets.Length, r.Hits.Length, r.Weapons.Length));
            Assert.Equal(range.Frames[12].States[3].Position, r.Frames[12].States[3].Position);
        }
        Assert.Equal(Compact.Peek(Convert.FromBase64String(files[0])).RecordedBy, range.RecordedBy);
    }

    [Fact]
    public void Version4_StillDecodes()
    {
        // From the Udon writer before version 5, with each coder: the harness's dogfight, 212 shots in five bursts.
        foreach (string file in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "CompactV4.txt")))
        {
            Recording r = Compact.Decode(Convert.FromBase64String(file));
            Assert.Equal((4, 2400, 212), (r.Vehicles.Length, r.Frames.Length, r.Bullets.Length));
            Assert.Null(r.Frames[0].States[0].Telemetry);
        }
    }

    [Theory]
    [InlineData("CompactV6.txt")]
    [InlineData("CompactV7.txt")]
    [InlineData("CompactV8.txt")]
    public void Versions6To8_StillDecode(string file)
    {
        Recording[] read = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, file)).Select(f => Compact.Decode(Convert.FromBase64String(f))).ToArray();
        foreach (Recording r in read)
        {
            Assert.Equal((4, 2400, 3249f), (r.Vehicles.Length, r.Frames.Length, r.Vehicles[1].FullFuelKilograms));
            Assert.All(r.Vehicles, v => Assert.Equal(System.Numerics.Vector3.Zero, v.Centre));
            Assert.Equal(read[0].Frames[^1].States[2], r.Frames[^1].States[2] with { Telemetry = read[0].Frames[^1].States[2].Telemetry });
        }
    }

    [Theory]
    [InlineData(Compact.Coder.Range)]
    [InlineData(Compact.Coder.Huffman)]
    public void Texts_AreWrittenOnce(Compact.Coder coder)
    {
        Recording With(string pilot, int events)
        {
            Recording r = Shooting();
            return new Recording
            {
                ReferenceLatitude = r.ReferenceLatitude, ReferenceLongitude = r.ReferenceLongitude, SeaLevel = r.SeaLevel, StartUtc = r.StartUtc, Gravity = r.Gravity,
                RecordedBy = pilot, Vehicles = r.Vehicles.Select(v => v with { Pilot = pilot }).ToArray(), Frames = r.Frames, Bullets = [], Hits = [],
                Events = Enumerable.Range(0, events).Select(i => new Recording.VehicleEvent(0.01f * (i + 1), Recording.EventKind.Pilot, 0, -1, i % 2 == 0 ? pilot : "")).ToArray(),
            };
        }
        const string name = "A pilot with a name that's rather long ｜◎｜";
        int few = Compact.Encode(With(name, 2), coder: coder).Length, many = Compact.Encode(With(name, 60), coder: coder).Length;
        Assert.True(many - few < 58 * 4, $"{many - few} bytes for 58 more events");

        Recording decoded = Compact.Decode(Compact.Encode(With(name, 60), coder: coder));
        Assert.Equal(name, decoded.RecordedBy);
        Assert.All(decoded.Vehicles, v => Assert.Equal(name, v.Pilot));
        Assert.Equal(name, Compact.Peek(Compact.Encode(With(name, 60), coder: coder)).RecordedBy);
        for (int i = 0; i < 60; i++) Assert.Equal((MathF.Round(0.01f * (i + 1), 2), i % 2 == 0 ? name : ""), (MathF.Round(decoded.Events[i].Time, 2), decoded.Events[i].Text));
    }

    [Theory]
    [InlineData(Compact.Coder.Range)]
    [InlineData(Compact.Coder.Huffman)]
    public void HealthAndFuel_SurviveCompact(Compact.Coder coder)
    {
        const int health = Recording.TelemetryIndex.Health, fuel = Recording.TelemetryIndex.Fuel;
        Recording recording = Shooting();
        for (int f = 0; f < recording.Frames.Length; f++)
            for (int v = 0; v < 2; v++)
            {
                var telemetry = new float[Recording.TelemetryIndex.Count];
                Array.Fill(telemetry, float.NaN);
                // Hit twice, down to almost nothing, then repaired. Fuel burns, then fills up. The other one knows neither until frame 20.
                telemetry[health] = v == 0 ? f < 30 ? 1f : f < 41 ? 0.553f : f < 60 ? 0.001f : 1f : f < 20 ? float.NaN : 0.5f;
                telemetry[fuel] = v == 0 ? f < 70 ? 1f - f * 0.0123f : 1f : float.NaN;
                recording.Frames[f].States[v] = recording.Frames[f].States[v] with { Telemetry = telemetry };
            }
        recording.Vehicles[0] = recording.Vehicles[0] with { FullFuelKilograms = 3200f };
        byte[] data = Compact.Encode(recording, coder: coder);
        Recording decoded = Compact.Decode(data);

        Assert.Equal(3200f, decoded.Vehicles[0].FullFuelKilograms);
        for (int f = 0; f < recording.Frames.Length; f++)
            for (int v = 0; v < 2; v++)
                foreach (int index in new[] { health, fuel })
                {
                    float was = recording.Frames[f].States[v].Telemetry![index], now = decoded.Frames[f].States[v].Telemetry![index];
                    Assert.Equal(float.IsNaN(was), float.IsNaN(now));
                    if (float.IsNaN(was)) continue;
                    // Fuel is at most a jump behind, between looks.
                    Assert.True(Math.Abs(was - now) <= (index == fuel ? 0.0501f : 0.0091f), $"frame {f}: {was} to {now}");
                }
        Assert.Equal(0.01f, decoded.Frames[50].States[0].Telemetry![health]); // Not dead.
        Assert.Equal(1f, decoded.Frames[70].States[0].Telemetry![fuel]); // Refuelled, at once.

        string[] lines = AcmiWriter.Write(decoded).Split('\n');
        Assert.Contains(lines, l => l.StartsWith("1,") && l.Contains(",Health=0.55"));
        Assert.Contains(lines, l => l.StartsWith("1,") && l.Contains(",FuelWeight=3200"));
        Assert.DoesNotContain(lines, l => l.StartsWith("2,") && l.Contains("FuelWeight"));

        // Trimmed, it starts with what it had at the cut.
        Recording cut = Compact.Decode(Compact.Encode(decoded, 10f, 12f, coder));
        Assert.Equal(decoded.Frames[40].States[0].Telemetry![health], cut.Frames[0].States[0].Telemetry![health]);
        Assert.Equal(decoded.Frames[44].States[0].Telemetry![fuel], cut.Frames[4].States[0].Telemetry![fuel]);
        // A decoded recording isn't looked at that rarely again: cut 2.5 s before its next look, the fuel still changes there.
        Recording late = Compact.Decode(Compact.Encode(decoded, 7.5f, 15f, coder));
        for (int f = 0; f < late.Frames.Length; f++) Assert.Equal(decoded.Frames[30 + f].States[0].Telemetry![fuel], late.Frames[f].States[0].Telemetry![fuel]);
    }

    [Theory]
    [InlineData(Compact.Coder.Range)]
    [InlineData(Compact.Coder.Huffman)]
    public void Centres_SurviveCompact(Compact.Coder coder)
    {
        Recording recording = Shooting();
        recording.Vehicles[0] = recording.Vehicles[0] with { Centre = new(0f, 1.5f, -0.88f) };
        recording.Vehicles[1] = recording.Vehicles[1] with { Centre = new(-12.346f, 0f, 250.004f) };
        Recording decoded = Compact.Decode(Compact.Encode(recording, coder: coder));
        Assert.Equal(new System.Numerics.Vector3(0f, 1.5f, -0.88f), decoded.Vehicles[0].Centre);
        Assert.Equal(new System.Numerics.Vector3(-12.35f, 0f, 250f), decoded.Vehicles[1].Centre);
        Assert.Equal(recording.Vehicles[0].Centre, Compact.Decode(Compact.Encode(decoded, 10f, 12f, coder)).Vehicles[0].Centre);
    }

    [Fact]
    public void Version9_HasCentres()
    {
        Recording recording = Recording.Parse(_VERSION6.Replace("JSTV 6", "JSTV 9").Replace("Allies no ", "Allies no 3000 0 1.5 -0.88 ").Replace("10 2800", "10 0.75")
            .Replace("0.5 990.5", "0.5").Replace("3.5 - -", "3.5 -"));
        Assert.Equal((3000f, new System.Numerics.Vector3(0f, 1.5f, -0.88f)), (recording.Vehicles[0].FullFuelKilograms, recording.Vehicles[0].Centre));
        Assert.Equal(0.5f, recording.Frames[0].States[0].Telemetry![Recording.TelemetryIndex.Throttle]);
    }

    [Fact]
    public void Fuel_IsStoredEvery10Seconds_OrWhenItJumps()
    {
        const int fuel = Recording.TelemetryIndex.Fuel;
        Recording recording = Shooting(); // 20 s, 4 frames a second.
        // Burns 4% in 20 s, so only the looks at 0, 10 and 20 s see it, but at 5.5 s it fills up by 20%, at 13 s it runs out, and at 15 s it isn't known.
        float Fuel(int f) => f < 22 ? 0.7f - f * 0.0005f : f < 52 ? 0.9f - f * 0.0005f : f < 60 ? 0f : float.NaN;
        for (int f = 0; f < recording.Frames.Length; f++)
        {
            var telemetry = new float[Recording.TelemetryIndex.Count];
            Array.Fill(telemetry, float.NaN);
            telemetry[fuel] = Fuel(f);
            recording.Frames[f].States[0] = recording.Frames[f].States[0] with { Telemetry = telemetry };
        }
        Recording decoded = Compact.Decode(Compact.Encode(recording));
        float[] now = decoded.Frames.Select(x => x.States[0].Telemetry![fuel]).ToArray();
        Assert.All(now[..22], x => Assert.Equal(0.7f, x));
        Assert.All(now[22..52], x => Assert.Equal(0.89f, x)); // The next look, 10 s after the jump, comes after it ran out.
        Assert.All(now[52..60], x => Assert.Equal(0f, x));
        Assert.All(now[60..], x => Assert.True(float.IsNaN(x)));
    }

    [Fact]
    public void Version7_HasFuelAsAFraction()
    {
        Recording recording = Recording.Parse(_VERSION6.Replace("JSTV 6", "JSTV 7").Replace("Allies no ", "Allies no 3000 ").Replace("10 2800", "10 0.75"));
        Assert.Equal(0.75f, recording.Frames[2].States[0].Telemetry![Recording.TelemetryIndex.Fuel]);
        Assert.Contains(AcmiWriter.Write(recording).Split('\n'), l => l.StartsWith("1,T=") && l.Contains(",FuelWeight=2250"));
    }

    [Fact]
    public void Version8_HasNoHeights()
    {
        Recording recording = Recording.Parse(_VERSION6.Replace("JSTV 6", "JSTV 8").Replace("Allies no ", "Allies no 3000 ").Replace("10 2800", "10 0.75")
            .Replace("0.5 990.5", "0.5").Replace("3.5 - -", "3.5 -"));
        Assert.True(float.IsNaN(recording.Frames[0].States[0].Telemetry![Recording.TelemetryIndex.Agl]));
        Assert.Equal(0.5f, recording.Frames[0].States[0].Telemetry![Recording.TelemetryIndex.Throttle]);
        Assert.Equal(1f, recording.Frames[0].States[0].Telemetry![Recording.TelemetryIndex.LandingGear]);
        Assert.DoesNotContain("AGL", AcmiWriter.Write(recording));
    }

    private const string _VERSION6 = "JSTV 6 REF 0 0 0 2026-01-01T00:00:00.25Z 0 -9.81 0 Kat Top%20Gun From%20the%20test. "
        + "OBJ 1 F-16C Air+FixedWing Blue Viper Kat 86-0254 Red%20Flag Allies no "
        + "FRAMES 3 0 0.0014 1000 0 0 0 0 1 200.25 1.016 0.5 990.5 0.25 0 1000 50 0 0 0 1 200.25 3.5 - - 0.5 0 1000 100 0 0 0 1 200.25 3.5 - - "
        + "CHANGES 3 0 0 4 1 0 0 10 2800 1 0 4 0 "
        + "SPAWNS 2 0.3 0.2 2 7 0 1000 100 0 0 1000 1 0 0 0.3 0.25 2 8 0 1000 50 0 0 1000 1 0 0 HITS 0 EVENTS 0 WEAPONS 0 WSAMPLES 0 END";

    [Fact]
    public void Version6_HasTelemetryAndMetadata()
    {
        Recording recording = Recording.Parse(_VERSION6);
        Assert.Equal((0, 0), (recording.Bullets[1].Vehicle, recording.Bullets[1].Gun));
        Assert.Equal(250, recording.StartUtc.Millisecond);
        Assert.Equal(1f, recording.Frames[0].States[0].Telemetry![Recording.TelemetryIndex.LandingGear]);
        Assert.Equal(0f, recording.Frames[2].States[0].Telemetry![Recording.TelemetryIndex.LandingGear]);
        Assert.Equal(2800f, recording.Frames[2].States[0].Telemetry![Recording.TelemetryIndex.FuelWeight]);
        Assert.True(float.IsNaN(recording.Frames[1].States[0].Telemetry![Recording.TelemetryIndex.Throttle]));
        Assert.True(float.IsNaN(recording.Frames[1].States[0].Telemetry![Recording.TelemetryIndex.Flaps]));

        string[] lines = AcmiWriter.Write(recording).Split('\n');
        Assert.Contains("0,Author=Kat", lines);
        Assert.Contains("0,Title=Top Gun", lines);
        Assert.Contains("0,ReferenceTime=2026-01-01T00:00:00.25Z", lines);
        Assert.Contains("0,Comments=From the test. Full recording: every recorded frame\\, bullet and hit.", lines);
        string first = lines.First(l => l.StartsWith("1,T="));
        foreach (string property in new[] { "VerticalGForce=1.02", "Throttle=0.5", "AGL=990.5", "LandingGear=1", "FuelWeight=2800", "Registration=86-0254", "Group=Red Flag", "Coalition=Allies", "Country=no", "TAS=200.25" })
            Assert.Contains("," + property, first);
        Assert.DoesNotContain("Flaps", first);
        Assert.Contains("|-0.001|", first); // East, in millimetres.
        // The gear comes up at the second frame, and what didn't change isn't written again.
        string second = lines[(Array.IndexOf(lines, "#0.25") + 1)..].First(l => l.StartsWith("1,") && l.Contains("T="));
        Assert.Contains(",LandingGear=0", second);
        Assert.DoesNotContain("FuelWeight", second);
        Assert.Contains("1,TriggerPressed=1", lines[Array.IndexOf(lines, "#0.2")..Array.IndexOf(lines, "#0.25")]);
        Assert.Single(lines, l => l == "1,TriggerPressed=0");
        Assert.Contains(lines, l => l.EndsWith(",Type=Projectile+Bullet,Parent=1,Color=Blue,Coalition=Allies"));
        Assert.Equal("Top Gun", recording.Trimmed(0.25f, 0.5f).Title);
    }

    [Fact]
    public void Version6_RefusesAChangeThatDoesntFit() =>
        Assert.Throws<FormatException>(() => Recording.Parse(_VERSION6.Replace("CHANGES 3 0 0 4", "CHANGES 3 9 0 4")));

    [Fact]
    public void Destroyed_IsDisabledUntilItRespawns()
    {
        string payload = "JSTV 3 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 OBJ 1 F-16C Air+FixedWing Blue Viper Kat FRAMES 2 0 0 0 0 0 0 0 1 0 10 0 0 0 0 0 0 1 0 "
            + "SPAWNS 0 HITS 0 EVENTS 2 2 1 0 -1 %00 6 6 0 -1 %00 END";
        string[] lines = AcmiWriter.Write(Recording.Parse(payload)).Split('\n');
        Assert.True(Array.IndexOf(lines, "1,Disabled=1") > Array.IndexOf(lines, "#2"));
        Assert.True(Array.IndexOf(lines, "1,Disabled=0") > Array.IndexOf(lines, "#6"));
    }
}
