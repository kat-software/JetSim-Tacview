
using System.Diagnostics;
using Xunit;

namespace KatSoftware.JetSim.Tacview.Converter.Tests;

/// <summary>Cut-off and scrambled files are refused with a FormatException, whatever is wrong with them, and quickly.</summary>
public class DamageTests
{
    private static IEnumerable<byte[]> Files(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, name)).Where(l => l != "").Select(Convert.FromBase64String);

    private static Recording Sample() =>
        Recording.Parse(LogReader.Read(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"))).Complete[0].Payload);

    private static IEnumerable<byte[]> Damaged(byte[] whole, int count, int seed)
    {
        var random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            byte[] bad = whole.ToArray();
            switch (i % 4)
            {
                case 0: bad = bad[..random.Next(bad.Length)]; break;
                case 1: bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8)); break;
                case 2: for (int k = 0; k < 20; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256); break;
                // After the magic and version, so it isn't refused for those.
                default: for (int k = 0; k < 4; k++) bad[5 + random.Next(Math.Min(bad.Length - 5, 60))] = (byte)random.Next(256); break;
            }
            yield return bad;
        }
    }

    [Theory]
    [InlineData("CompactV1.txt")]
    [InlineData("CompactV3.txt")]
    [InlineData("CompactV4.txt")]
    [InlineData("CompactV5.txt")]
    public void OldCompact_IsRefusedOrRead(string file)
    {
        // Without a checksum, some damage reads as another recording. It mustn't throw anything else, or take forever.
        foreach (byte[] whole in Files(file))
            foreach (byte[] bad in Damaged(whole, 400, 5))
            {
                var watch = Stopwatch.StartNew();
                try { Compact.Decode(bad); }
                catch (FormatException) { }
                Assert.True(watch.Elapsed.TotalSeconds < 5, $"{watch.Elapsed.TotalSeconds} s: {Convert.ToBase64String(bad)}");
                try { Compact.Peek(bad); }
                catch (FormatException) { }
            }
    }

    [Theory]
    [InlineData(Compact.Coder.Range)]
    [InlineData(Compact.Coder.Huffman)]
    public void Compact_IsAlwaysRefused(Compact.Coder coder)
    {
        byte[] whole = Compact.Encode(Sample(), coder: coder);
        Compact.Decode(whole);
        foreach (byte[] bad in Damaged(whole, 2000, 6))
            // A changed version byte reads as a version without a checksum.
            if (!bad.SequenceEqual(whole) && bad.Length > 4 && bad[4] == whole[4]) Assert.Throws<FormatException>(() => Compact.Decode(bad));
    }

    [Fact]
    public void EveryChangedByte_IsNoticed()
    {
        byte[] whole = Compact.Encode(Sample());
        for (int i = 5; i < whole.Length; i++)
        {
            byte[] bad = whole.ToArray();
            bad[i] ^= 0x10;
            Assert.Throws<FormatException>(() => Compact.Decode(bad));
        }
    }

    [Fact]
    public void Version5_StillDecodes()
    {
        // From the Udon writer before the checksum, one with each coder.
        Recording[] read = Files("CompactV5.txt").Select(Compact.Decode).ToArray();
        Assert.Equal(2, read.Length);
        Assert.All(read, r => Assert.Equal(4, r.Vehicles.Length));
        Assert.False(float.IsNaN(read[0].Frames[10].States[0].Telemetry![Recording.TelemetryIndex.Fuel]));
        Assert.NotEmpty(read[1].Bullets);
    }

    [Fact]
    public void TextExport_IsRefusedOrRead()
    {
        string payload = LogReader.Read(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SampleLog.txt"))).Complete[0].Payload;
        var random = new Random(7);
        for (int i = 0; i < 1500; i++)
        {
            string[] tokens = payload.Split(' ');
            if (i % 3 == 0) tokens = tokens[..random.Next(tokens.Length)];
            else
                for (int k = 0; k < 3; k++)
                    tokens[random.Next(i % 3 == 1 ? 60 : tokens.Length)] = random.Next(6) switch { 0 => "-1", 1 => "999999999", 2 => "x", 3 => "99999999999999999999", 4 => "NaN", _ => "3" };
            try { AcmiWriter.Write(Recording.FromLog(string.Join(' ', tokens))); }
            catch (FormatException) { }
        }
    }

    [Fact]
    public void CompactExport_IsRefused()
    {
        string payload = "JSTVC 1 " + Convert.ToBase64String(Compact.Encode(Sample()));
        foreach (string bad in new[] { "JSTVC", "JSTVC 1", "JSTVC 1 !!!", payload[..^7], payload.Replace("JSTVC 1 ", "JSTVC 1 AAAA") })
            Assert.Throws<FormatException>(() => Recording.FromLog(bad));
    }

    [Fact]
    public void LogLines_ThatDontAddUp_AreIncomplete()
    {
        LogReader.ReadResult result = LogReader.Read([
            "[JetSimTacview] a 1/3 JSTV", "[JetSimTacview] a 2/3 8", "[JetSimTacview] a 5/3 END",
            "[JetSimTacview] b 99999999999999999999/3 JSTV", "[JetSimTacview] c 1/99999999999999999999 JSTV", "[JetSimTacview] d 0/1 JSTV"]);
        Assert.Empty(result.Complete);
    }
}
