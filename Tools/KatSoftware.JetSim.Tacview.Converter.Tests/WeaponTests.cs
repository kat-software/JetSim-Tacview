using System.Globalization;
using System.Numerics;
using Xunit;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

public class WeaponTests
{
    [Fact]
    public void LookRotation_MatchesUnity()
    {
        Quaternion q = Weapons.LookRotation(new Vector3(1f, 0f, 0f), Vector3.UnitY);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, q), Vector3.UnitX) < 1e-5f);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, q), Vector3.UnitY) < 1e-5f);
        Assert.Equal(Quaternion.Identity, Weapons.LookRotation(Vector3.UnitZ, Vector3.UnitY));

        // Nose down and to the side still keeps its up towards the sky.
        Vector3 dive = Vector3.Normalize(new Vector3(1f, -2f, 0.5f));
        Quaternion diving = Weapons.LookRotation(dive, Vector3.UnitY);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, diving), dive) < 1e-5f);
        Assert.True(Vector3.Transform(Vector3.UnitY, diving).Y > 0f);
    }

    [Theory]
    [InlineData(0.1f, 0.02f)]
    [InlineData(0.1f, 1f / 90f)]
    [InlineData(0f, 0.02f)]
    [InlineData(2f, 0.02f)]
    public void BombFall_MatchesUnitysDragSteps(float drag, float dt)
    {
        var bomb = new Recording.WeaponTrack(Recording.WeaponKind.Bomb, "Mk-82", 0, 1f, 20f, true, Vector3.Zero,
            1f, new Vector3(0f, 2000f, 0f), new Vector3(250f, 0f, 0f), drag, dt);
        var gravity = new Vector3(0f, -9.81f, 0f);

        // Unity's steps: gravity, then drag, then move.
        Vector3 x = bomb.ReleasePosition, v = bomb.ReleaseVelocity;
        int steps = (int)MathF.Round(10f / dt);
        for (int i = 0; i < steps; i++)
        {
            v = (v + gravity * dt) * (1f - drag * dt);
            x += v * dt;
        }

        float time = bomb.ReleaseTime + steps * dt;
        Assert.True(Vector3.Distance(Weapons.BombPosition(bomb, gravity, time), x) < 0.05f, $"{Weapons.BombPosition(bomb, gravity, time)} against {x}");
        Assert.True(Vector3.Distance(Weapons.BombVelocity(bomb, gravity, time), v) < 0.01f);
    }

    [Fact]
    public void Version5_WritesMissilesAndBombsToTacview()
    {
        static string F(float f) => f.ToString(CultureInfo.InvariantCulture);
        string frame(float t) => $"{F(t)} 0 1500 {F(t * 200f)} 0 0 0 1 200 ";
        string payload = "JSTV 5 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 "
            + "OBJ 1 F-16C Air+FixedWing Blue Viper%201-1 %00 "
            + "FRAMES 4 " + frame(0) + frame(1) + frame(2) + frame(3)
            + "SPAWNS 0 HITS 0 EVENTS 0 "
            + "WEAPONS 2 "
            // A missile from 0.5 s to 1.5 s that exploded, and a bomb released at 1 s that hit at 2.8 s.
            + "0 AIM-9 0 0.5 1.5 1 0 1500 900 0 0 0 0 0 0 0 0 0 "
            + "1 Mk-82 0 1 2.8 1 330 1480 200 1 0 1500 200 250 0 0 0.1 0.02 "
            + "WSAMPLES 3 0.5 0 0 1500 100 0 0 0 1 1 0 0 1500 500 0 0 0 1 1.5 0 0 1500 900 0 0 0 1 END";

        Recording recording = Recording.Parse(payload);
        Assert.Equal(2, recording.Weapons.Length);
        Assert.Equal(3, recording.WeaponSamples.Length);

        string[] lines = AcmiWriter.Write(recording).Split('\n');
        Assert.Single(lines, l => l.StartsWith("300000000,") && l.Contains(",Type=Weapon+Missile,Name=AIM-9,Parent=1"));
        Assert.Equal(3, lines.Count(l => l.StartsWith("300000000,T=")));
        Assert.Contains("-300000000", lines);
        Assert.Single(lines, l => l.StartsWith("300000001,") && l.Contains(",Type=Weapon+Bomb,Name=Mk-82,Parent=1"));
        // A step every quarter second from the release, then where it ended.
        Assert.Equal(9, lines.Count(l => l.StartsWith("300000001,T=")));
        Assert.Contains(lines, l => l.StartsWith("400000000,") && l.Contains("Type=Misc+Explosion"));
        Assert.Contains(lines, l => l.StartsWith("400000001,") && l.Contains("Type=Misc+Explosion"));
    }

    [Fact]
    public void Trimming_KeepsTheWeaponsInTheRange_AndMovesTheirTimes()
    {
        static string F(float f) => f.ToString(CultureInfo.InvariantCulture);
        string frame(float t) => $"{F(t)} 0 1500 {F(t * 200f)} 0 0 0 1 200 ";
        string payload = "JSTV 5 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 OBJ 1 F-16C Air+FixedWing Blue Viper %00 "
            + "FRAMES 6 " + frame(0) + frame(1) + frame(2) + frame(3) + frame(4) + frame(5) + "SPAWNS 0 HITS 0 EVENTS 0 "
            + "WEAPONS 2 0 First 0 0.2 0.8 1 0 0 0 0 0 0 0 0 0 0 0 0 0 Second 0 2.5 4 1 0 0 0 0 0 0 0 0 0 0 0 0 "
            + "WSAMPLES 4 0.2 0 0 0 0 0 0 0 1 0.8 0 0 0 0 0 0 0 1 2.5 1 0 0 0 0 0 0 1 4 1 0 0 0 0 0 0 1 TRIM 2 5 END";

        Recording cut = Recording.Parse(payload);
        Recording.WeaponTrack second = Assert.Single(cut.Weapons);
        Assert.Equal("Second", second.Name);
        Assert.Equal(0.5f, second.Start, 3);
        Assert.Equal(2f, second.End, 3);
        Assert.Equal(2, cut.WeaponSamples.Length);
        Assert.All(cut.WeaponSamples, s => Assert.Equal(0, s.Track));
    }
}
