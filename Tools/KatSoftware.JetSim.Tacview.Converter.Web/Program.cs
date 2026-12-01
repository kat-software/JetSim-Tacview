using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace KatSoftware.JetSim.Tacview.Converter.Web;

/// <summary>What the page's JavaScript calls. A recording is read once, then its files are fetched.</summary>
[SupportedOSPlatform("browser")]
public static partial class Program
{
    private static LogReader.ReadResult _log = new([], []);
    private static Conversion? _conversion;

    public static void Main()
    {
    }

    /// <summary>Reads a log, or only its recorder lines. Returns the complete recordings' IDs.</summary>
    [JSExport]
    internal static string[] ReadLog(string text)
    {
        _conversion = null;
        _log = LogReader.Read(text.Split('\n'));
        return _log.Complete.Select(r => r.Id).ToArray();
    }

    [JSExport]
    internal static string[] GetIncomplete() => _log.Incomplete.ToArray();

    /// <summary>Converts one of the complete recordings. Throws if it can't be read.</summary>
    [JSExport]
    internal static void Convert(int index)
    {
        _conversion = null;
        _conversion = Conversion.From(_log.Complete[index]);
    }

    /// <summary>Converts an ACMI file of any game. Throws if it can't be read.</summary>
    [JSExport]
    internal static void ConvertAcmi(byte[] file, string fileName)
    {
        _conversion = null;
        _conversion = Conversion.FromAcmi(new MemoryStream(file), fileName);
    }

    [JSExport]
    internal static string GetFileName() => _conversion!.FileName;

    [JSExport]
    internal static string GetSummary() => _conversion!.Summary;

    [JSExport]
    internal static byte[] GetAcmi() => _conversion!.Acmi ?? [];

    [JSExport]
    internal static string GetCompactFileName() => _conversion!.CompactFileName;

    [JSExport]
    internal static byte[] GetCompact() => _conversion!.Compact();
}
