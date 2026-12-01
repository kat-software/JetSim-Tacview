
using KatSoftware.JetSim.Tacview.Converter;

// Usage: JetSimTacview [log file] [--out <folder>]
// Without a log file it reads the newest VRChat log. Files go to the current folder unless --out says otherwise.

int exitCode = Convert(args);

// Started with no arguments usually means double-clicked, where the window would close before anyone reads it.
if (args.Length == 0 && !Console.IsInputRedirected)
{
    Console.WriteLine();
    Console.WriteLine("Press any key to close.");
    Console.ReadKey(intercept: true);
}

return exitCode;

static int Convert(string[] args)
{
    string? logPath = null;
    string outputFolder = Directory.GetCurrentDirectory();

    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--out" && i + 1 < args.Length) outputFolder = args[++i];
        else if (args[i] is "-h" or "--help")
        {
            Console.WriteLine("Usage: JetSimTacview [log file] [--out <folder>]");
            Console.WriteLine("Converts JetSim Tacview recordings in a VRChat or Unity Editor log into .zip.acmi files.");
            Console.WriteLine("Without a log file it reads the newest log in %USERPROFILE%\\AppData\\LocalLow\\VRChat\\VRChat.");
            return 0;
        }
        else logPath = args[i];
    }

    logPath ??= NewestVRChatLog();
    if (logPath == null || !File.Exists(logPath))
    {
        Console.Error.WriteLine(logPath == null ? "Couldn't find a VRChat log. Pass the log path as an argument." : $"Log not found: {logPath}");
        return 1;
    }

    Console.WriteLine($"Reading {logPath}");
    LogReader.ReadResult result = LogReader.Read(LogReader.ReadLines(logPath));

    foreach (string incomplete in result.Incomplete)
        Console.Error.WriteLine($"Skipped recording {incomplete}. The export may still be running, or the game closed before it finished.");

    if (result.Complete.Count == 0)
    {
        Console.Error.WriteLine("No complete recordings in this log.");
        return result.Incomplete.Count > 0 ? 1 : 2;
    }

    Directory.CreateDirectory(outputFolder);
    int failures = 0;

    foreach (LogReader.LogRecording logRecording in result.Complete)
    {
        try
        {
            Conversion conversion = Conversion.From(logRecording);
            string path = Path.Combine(outputFolder, conversion.FileName);
            File.WriteAllBytes(path, conversion.Acmi);
            Console.WriteLine($"Wrote {path} ({conversion.Summary})");

            string compactPath = Path.Combine(outputFolder, conversion.CompactFileName);
            byte[] compact = conversion.Compact();
            File.WriteAllBytes(compactPath, compact);
            Console.WriteLine($"Wrote {compactPath} ({compact.Length / 1000f:F1} KB, for loading in the world from a URL)");
        }
        // One that can't be read or written mustn't stop the others.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            failures++;
            Console.Error.WriteLine($"Couldn't read recording {logRecording.Id}: {e.Message}");
        }
    }

    return failures == 0 ? 0 : 1;
}

static string? NewestVRChatLog()
{
    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "VRChat", "VRChat");
    if (!Directory.Exists(folder)) return null;

    return new DirectoryInfo(folder)
        .GetFiles("output_log_*.txt")
        .OrderByDescending(f => f.LastWriteTimeUtc)
        .FirstOrDefault()?.FullName;
}
