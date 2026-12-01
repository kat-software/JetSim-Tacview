namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>The files one recording turns into, whether the exe or the web page writes them.</summary>
public sealed class Conversion
{
    private readonly Recording _recording;
    private readonly string? _payload;

    /// <summary>The .zip.acmi file's name, or the ACMI file's it came from.</summary>
    public string FileName { get; }

    /// <summary>The .jstc file's.</summary>
    public string CompactFileName { get; }

    /// <summary>The .zip.acmi file, or null when it came from one.</summary>
    public byte[]? Acmi { get; }

    /// <summary>What's in it.</summary>
    public string Summary { get; }

    private Conversion(LogReader.LogRecording logRecording)
    {
        _payload = logRecording.Payload;
        _recording = Recording.FromLog(_payload);
        // A trimmed or shared export of the same flight starts in the same second, so its ID's suffix keeps the files apart.
        string name = AcmiWriter.FileName(_recording);
        int dash = logRecording.Id.IndexOf('-');
        if (dash >= 0) name = name.Replace(".zip.acmi", logRecording.Id[dash..] + ".zip.acmi");
        FileName = name;
        CompactFileName = name.Replace(".zip.acmi", Recording.CompactExtension);
        Acmi = AcmiWriter.WriteZip(_recording);
        Summary = Describe();
    }

    private Conversion(Stream acmi, string fileName)
    {
        _recording = AcmiReader.Read(acmi);
        FileName = Path.GetFileName(fileName);
        CompactFileName = AcmiReader.CompactName(fileName);
        Summary = Describe();
    }

    public static Conversion From(LogReader.LogRecording logRecording) => new(logRecording);

    /// <summary>From an ACMI file of any game, for the compact format.</summary>
    public static Conversion FromAcmi(Stream acmi, string fileName) => new(acmi, fileName);

    private string Describe() => $"{_recording.Vehicles.Length} vehicles, {_recording.Frames.Length} frames, {_recording.Bullets.Length} bullets, {_recording.Weapons.Length} missiles and bombs, {Count(Recording.EventKind.Destroyed)} kills, {Count(Recording.EventKind.Hit)} hits on aircraft, {Count(Recording.EventKind.Flares)} flare and {Count(Recording.EventKind.Chaff)} chaff drops, {_recording.Events.Length} events";

    /// <summary>The compact format, to host for a VRCUrl. A compact export is written as it came, not thinned again.</summary>
    public byte[] Compact() => (_payload != null ? Recording.CompactFromLog(_payload) : null) ?? Converter.Compact.Encode(_recording);

    private int Count(Recording.EventKind kind) => _recording.Events.Count(e => e.Kind == kind);
}
