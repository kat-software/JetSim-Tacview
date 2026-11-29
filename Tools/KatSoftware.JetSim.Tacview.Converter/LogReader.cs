
using System.Text.RegularExpressions;

namespace KatSoftware.JetSim.Tacview.Converter;

/// <summary>Finds the recorder's chunks in a log and puts each recording back together.</summary>
public static partial class LogReader
{
    // VRChat puts a timestamp and log level in front of the message, and the Unity Editor log doesn't, so only match the tag onwards.
    [GeneratedRegex(@"\[JetSimTacview\] (\S+) (\d+)/(\d+) (.*)$")]
    private static partial Regex ChunkLine();

    public sealed record LogRecording(string Id, string Payload);

    public sealed record ReadResult(List<LogRecording> Complete, List<string> Incomplete);

    public static ReadResult Read(IEnumerable<string> lines)
    {
        var chunks = new Dictionary<string, (int Total, Dictionary<int, string> Parts)>();
        var order = new List<string>();

        foreach (string rawLine in lines)
        {
            Match match = ChunkLine().Match(rawLine.TrimEnd('\r'));
            if (!match.Success) continue;

            string id = match.Groups[1].Value;
            if (!int.TryParse(match.Groups[2].Value, out int index) || !int.TryParse(match.Groups[3].Value, out int total) || index < 1 || index > total) continue;

            // Recording again in the same second would reuse the id, so a new first chunk starts over.
            if (index == 1 || !chunks.ContainsKey(id))
            {
                if (!chunks.ContainsKey(id)) order.Add(id);
                chunks[id] = (total, new Dictionary<int, string>());
            }

            chunks[id].Parts[index] = match.Groups[4].Value;
        }

        var complete = new List<LogRecording>();
        var incomplete = new List<string>();

        foreach (string id in order)
        {
            (int total, Dictionary<int, string> parts) = chunks[id];
            if (parts.Count != total)
            {
                incomplete.Add($"{id} ({parts.Count} of {total} chunks)");
                continue;
            }

            string payload = string.Join(' ', Enumerable.Range(1, total).Select(i => parts[i]));
            complete.Add(new LogRecording(id, payload));
        }

        return new ReadResult(complete, incomplete);
    }

    /// <summary>Reads a log that VRChat or Unity may still be writing to.</summary>
    public static IEnumerable<string> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line;
    }
}
