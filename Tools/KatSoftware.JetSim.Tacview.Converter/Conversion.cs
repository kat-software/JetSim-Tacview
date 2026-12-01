namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>The files one exported recording turns into, whether the exe or the web page writes them.</summary>
public sealed class Conversion
{
    private readonly Recording _recording;
    private readonly string _payload;

    /// <summary>The .zip.acmi file's name.</summary>
    public string FileName { get; }

    /// <summary>The .jstc file's, the same but for its extension.</summary>
    public string CompactFileName => FileName.Replace(".zip.acmi", Recording.CompactExtension);

    /// <summary>The .zip.acmi file.</summary>
    public byte[] Acmi { get; }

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
        Acmi = AcmiWriter.WriteZip(_recording);
        Summary = $"{_recording.Vehicles.Length} vehicles, {_recording.Frames.Length} frames, {_recording.Bullets.Length} bullets, {Count(Recording.EventKind.Hit)} hits on aircraft, {Count(Recording.EventKind.Flares)} flare and {Count(Recording.EventKind.Chaff)} chaff drops, {_recording.Events.Length} events";
    }

    public static Conversion From(LogReader.LogRecording logRecording) => new(logRecording);

    /// <summary>The compact format, to host for a VRCUrl. A compact export is written as it came, not thinned again.</summary>
    public byte[] Compact() => Recording.CompactFromLog(_payload) ?? Converter.Compact.Encode(_recording);

    private int Count(Recording.EventKind kind) => _recording.Events.Count(e => e.Kind == kind);
}
