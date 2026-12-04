
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using Xunit;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

public class AcmiTests
{
    private static Recording Read(string text) => AcmiReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    private static string File(params string[] lines) => "\uFEFFFileType=text/acmi/tacview\nFileVersion=2.2\n" + string.Join('\n', lines) + "\n";

    private static Vector3 At(Recording recording, int vehicle, float time) => recording.Frames.MinBy(f => Math.Abs(f.Time - time))!.States[vehicle].Position;

    [Fact]
    public void OwnFile_GoesBackToWhereItWas()
    {
        Recording original = Recording.Parse(LogReader.Read(System.IO.File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"))).Complete[0].Payload);

        Recording read = AcmiReader.Read(new MemoryStream(AcmiWriter.WriteZip(original)));

        Assert.Equal(original.Vehicles.Select(v => (v.Name, v.Callsign, v.Color, v.ObjectType)), read.Vehicles.Select(v => (v.Name, v.Callsign, v.Color, v.ObjectType)));
        Assert.Equal(original.StartUtc, read.StartUtc);
        // The parked ones don't move, so the file ends with the last thing that did.
        for (int v = 0; v < original.Vehicles.Length; v++)
        {
            Assert.True(Vector3.Distance(original.Frames[0].States[v].Position - new Vector3(0f, (float)original.SeaLevel, 0f), read.Frames[0].States[v].Position) < 0.05f);
            Assert.True(Math.Abs(Quaternion.Dot(original.Frames[0].States[v].Rotation, read.Frames[0].States[v].Rotation)) > 0.99999f);
        }
        Assert.Equal(56, read.Bullets.Length);
        // The log doesn't say who fired them. The one they came from did.
        Assert.All(read.Bullets, b => Assert.Equal(1, b.Vehicle));
        Recording.Bullet first = original.Bullets.MinBy(b => b.SpawnTime)!;
        Assert.Contains(read.Bullets, b => Vector3.Distance(b.Velocity, first.Velocity) < 5f);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(37, 0, 0)]
    [InlineData(-120, 33, 271)]
    [InlineData(15, -70, 100)]
    public void Attitude_GoesBothWays(double roll, double pitch, double heading)
    {
        (double r, double p, double h) = FlatWorldProjection.Attitude(FlatWorldProjection.FromAttitude(roll, pitch, heading));
        Assert.Equal(roll, r, 2);
        Assert.Equal(pitch, p, 2);
        Assert.Equal(0d, Math.Abs(h - heading) % 360d, 2);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(43d)]
    [InlineData(-60d)]
    public void Projection_GoesBothWays(double latitude)
    {
        var projection = new FlatWorldProjection(latitude, 100d);
        var place = new Vector3(-31234f, 4567f, 22222f);
        FlatWorldProjection.Projected p = projection.Project(place);
        Assert.True(Vector3.Distance(place, projection.Unproject(p.Longitude, p.Latitude, p.Altitude, out double convergence)) < 0.02f);
        Assert.Equal(p.Convergence, convergence, 6);
    }

    [Fact]
    public void Dcs_ReadsWhatItLeavesOut()
    {
        // As DCS writes it: no events, no parents, only what changed in each line, and a flight that ends in debris.
        Recording recording = Read(File(
            "0,ReferenceTime=2011-07-01T14:45:00Z", "0,Title=One\\, two", "0,Author=Someone", "0,Comments=First\\", "second\\, line\\", "", "0,ReferenceLongitude=34", "0,ReferenceLatitude=39",
            "40000001,T=7.6|3.1|2000|617414|-291014,Type=Navaid+Static+Bullseye,Color=Blue",
            "#0.5",
            "201,T=5|5|5000||0.3|90|0|0|86,Type=Air+FixedWing,Name=FA-18C_hornet,Pilot=Alpha\\, the first,Group=G1,Color=Blue,Coalition=Enemies,IAS=200",
            "301,T=5.02|5|5000|||90|1734|0|86,Type=Air+FixedWing,Name=MiG-29A,Pilot=Bravo,Group=G2,Color=Red",
            "401,T=5.5|5.5|10,Type=Ground+Vehicle,Name=Truck,Color=Red",
            "501,T=5.6|5.6|10|||0|0|0|0,Type=Air+FixedWing,Name=Parked,Color=Red",
            "#10.5",
            "201,T=5.02|||||||1735|", "301,T=5.04|||||||3470|",
            "a01,T=5.0201|5|5000,Type=Weapon+Missile,Name=AIM_9,Color=Blue",
            "b01,T=5.04|5|4999,Type=Misc+Decoy+Flare,Color=Violet,Coalition=Neutral", "b02,T=5.04|5|4999,Type=Misc+Decoy+Flare,Color=Violet",
            "#15.5",
            "201,T=5.03", "301,T=5.05",
            "a01,T=5.05",
            "#15.6",
            "-a01", "c01,T=5.0501|5|4990,Type=Misc+Shrapnel,Color=Violet", "-301", "-b01", "-b02",
            "#30.5",
            "201,T=5.06",
            "302,T=5|5.01|5000,Type=Air+FixedWing,Name=MiG-29A,Pilot=Bravo,Group=G2,Color=Red",
            "#40.5",
            "201,T=5.08", "302,T=5.02"));

        Assert.Equal("One, two", recording.Title);
        Assert.Equal("First\nsecond, line", recording.Comments.TrimEnd());
        Assert.Equal(new DateTime(2011, 7, 1, 14, 45, 0, 500, DateTimeKind.Utc), recording.StartUtc);
        // Two aircraft and the truck, not the parked one. The second one's pilot came back in a new one.
        Assert.Equal(["FA-18C_hornet", "MiG-29A", "Truck"], recording.Vehicles.Select(v => v.Name));
        Assert.Equal("Alpha, the first", recording.Vehicles[0].Pilot);
        Assert.Equal(161, recording.Frames.Length);
        Assert.Equal(40f, recording.Frames[^1].Time);

        // East is -X, at 39 + 5 degrees, where 0.02 degrees are 1604 m.
        float moved = At(recording, 0, 0f).X - At(recording, 0, 10f).X;
        Assert.Equal(1604f, moved, 1f);
        // Yaw 90 is east.
        Assert.True(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, recording.Frames[0].States[0].Rotation), -Vector3.UnitX) > 0.999f);
        Assert.Equal(160.6f, recording.Frames[8].States[0].TrueAirSpeed, 3f);

        Recording.VehicleEvent kill = Assert.Single(recording.Events, e => e.Kind == Recording.EventKind.Destroyed);
        Assert.Equal((1, 0, "Alpha, the first"), (kill.Vehicle, kill.Other, kill.Text));
        Assert.Equal(15.1f, kill.Time, 2);
        Assert.Equal(30f, Assert.Single(recording.Events, e => e.Kind == Recording.EventKind.Respawned).Time, 2);
        Recording.VehicleEvent flares = Assert.Single(recording.Events, e => e.Kind == Recording.EventKind.Flares);
        Assert.Equal((1, 2), (flares.Vehicle, flares.Other));
        Assert.DoesNotContain(recording.Events, e => e.Kind is Recording.EventKind.Left or Recording.EventKind.Returned);

        Recording.WeaponTrack missile = Assert.Single(recording.Weapons);
        Assert.Equal(("AIM_9", 0, true), (missile.Name, missile.Launcher, missile.Exploded));
        Assert.Equal(2, recording.WeaponSamples.Length);

        // And it goes through the compact format.
        Recording decoded = Compact.Decode(Compact.Encode(recording));
        Assert.True(Vector3.Distance(At(recording, 0, 20f), At(decoded, 0, 20f)) < 5f);
        Assert.Equal(recording.Events.Length, decoded.Events.Length);
    }

    [Fact]
    public void Events_SayWhoLeftAndWhoWasDestroyed()
    {
        Recording recording = Read(File(
            "#0", "1,T=0|0|100,Type=Air+FixedWing,Name=A,Pilot=One,Color=Red", "2,T=0.1|0|100,Type=Air+FixedWing,Name=B,Pilot=Two,Color=Blue", "3,T=0.2|0|100,Type=Air+Rotorcraft,Name=C,Color=Blue",
            "#5", "1,T=0.01||", "2,T=0.11||", "3,T=0.21||", "0,Event=TakenOff|1|A took off",
            "#6", "0,Event=LeftArea|1|", "-1", "0,Event=Destroyed|2|", "0,Event=Message|2|3|B was shot down by C",
            "#7", "-2", "3,Pilot=Three",
            "#9", "3,T=0.3||"));

        Assert.Equal(6f, Assert.Single(recording.Events, e => e.Kind == Recording.EventKind.Left && e.Vehicle == 0).Time);
        Recording.VehicleEvent kill = Assert.Single(recording.Events, e => e.Kind == Recording.EventKind.Destroyed);
        Assert.Equal((1, 2, 6f), (kill.Vehicle, kill.Other, kill.Time));
        Assert.Contains(recording.Events, e => e.Kind == Recording.EventKind.TakeOff && e.Vehicle == 0);
        Assert.Contains(recording.Events, e => e.Kind == Recording.EventKind.Pilot && e.Vehicle == 2 && e.Text == "Three");
    }

    [Fact]
    public void FlatMap_WithoutAGlobe()
    {
        Recording recording = Read(File(
            "#0", "1,T=|||0|0|90|1000|2000|90,Type=Air+FixedWing,Name=A,Color=Red,Health=1,FuelWeight=1000,FuelWeight2=1000", "2,T=||300|10000|12000,Type=Projectile+Shell,Color=Red",
            "#2", "1,T=||500|0|0|90|1400|2000|90,Health=0.5,FuelWeight=500", "2,T=||300|10400|12000"));

        Assert.Equal(400f, At(recording, 0, 0f).X - At(recording, 0, 2f).X, 0.1f);
        Assert.True(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, recording.Frames[0].States[0].Rotation), -Vector3.UnitX) > 0.999f);
        Assert.Equal(0.5f, recording.Frames[^1].States[0].Telemetry![Recording.TelemetryIndex.Health]);
        Assert.Equal(0.75f, recording.Frames[^1].States[0].Telemetry![Recording.TelemetryIndex.Fuel]);
        Assert.Equal(200f, Assert.Single(recording.Bullets).Velocity.X * -1f, 1f);
    }

    [Fact]
    public void Ships_WhenThereAreNoAircraft() =>
        Assert.Equal("Ship", Assert.Single(Read(File("#0", "1,T=0|0|0,Type=Sea+Watercraft,Name=Ship", "#9", "1,T=0.1||")).Vehicles).Name);

    [Fact]
    public void DateLine_IsntAcrossTheWorld()
    {
        Recording recording = Read(File("#0", "1,T=179.99|0|0,Type=Air+FixedWing,Name=A", "#9", "1,T=-179.99||"));
        Assert.Equal(0.02f * 111320f, Vector3.Distance(At(recording, 0, 0f), At(recording, 0, 9f)), 5f);
    }

    [Fact]
    public void CutOffZip_IsReadAsFarAsItGoes()
    {
        var lines = new List<string> { "#0", "1,T=0|0|100,Type=Air+FixedWing,Name=A" };
        for (int i = 1; i < 2000; i++)
        {
            lines.Add("#" + i);
            lines.Add("1,T=" + (i * 0.001 + Math.Sin(i * 12.9898) * 0.0001).ToString(CultureInfo.InvariantCulture) + "||");
        }
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("data.acmi").Open())) writer.Write(File([.. lines]));

        Recording whole = AcmiReader.Read(new MemoryStream(file.ToArray()));
        Recording half = AcmiReader.Read(new MemoryStream(file.ToArray()[..(int)(file.Length / 2)]));

        Assert.Equal(1999f, whole.Frames[^1].Time);
        Assert.InRange(half.Frames[^1].Time, 300f, 1700f);
        Assert.True(Vector3.Distance(At(whole, 0, 200f) - At(whole, 0, 100f), At(half, 0, 200f) - At(half, 0, 100f)) < 1f);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("hello there", "isn't an ACMI file")]
    [InlineData("FileType=text/acmi/tacview\nFileVersion=1.5\n", "ACMI 1.5")]
    [InlineData("FileType=text/acmi/tacview\nFileVersion=2.1\n", "no aircraft")]
    [InlineData("FileType=text/acmi/tacview\nFileVersion=2.2\n0,PlaybackDelay=600.000000\n#0\n1,T=0|0|0,Type=Air+FixedWing\n", "PlaybackDelay")]
    public void WhatItCantRead_SaysWhy(string text, string why) => Assert.Contains(why, Assert.Throws<FormatException>(() => Read(text)).Message);

    [Theory]
    [InlineData("C:/a/Fight.zip.acmi", "Fight.jstc")]
    [InlineData("Fight 1.2.txt.acmi", "Fight 1.2.jstc")]
    [InlineData("Fight.ACMI", "Fight.jstc")]
    public void CompactName(string name, string compact) => Assert.Equal(compact, AcmiReader.CompactName(name));
}
