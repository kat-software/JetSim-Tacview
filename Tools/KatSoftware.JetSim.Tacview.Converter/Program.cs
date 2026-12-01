
using KatSoftware.JetSim.Tacview.Converter;

// Usage: JetSimTacview [files] [--out <folder>]
// A VRChat log's recordings become .zip.acmi and .jstc files in the current folder. An ACMI file, from any game, becomes a .jstc
// file beside it. Without any file it reads the newest VRChat log. Files dropped on the exe are the same as files named here.

int exitCode = Convert(args);

// Double-clicked, or with files dropped on it, the window would close before anyone reads it.
if (!Console.IsInputRedirected && (args.Length == 0 || WindowIsOurs()))
{
    Console.WriteLine();
    Console.WriteLine("Press any key to close.");
    Console.ReadKey(intercept: true);
}

return exitCode;

static int Convert(string[] args)
{
    var files = new List<string>();
    string? outputFolder = null;

    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--out" && i + 1 < args.Length) outputFolder = args[++i];
        else if (args[i] is "-h" or "--help")
        {
            Console.WriteLine("Usage: JetSimTacview [files] [--out <folder>]");
            Console.WriteLine("Converts JetSim Tacview recordings in VRChat or Unity Editor logs into .zip.acmi files for Tacview and .jstc files for the world,");
            Console.WriteLine("and ACMI files of any game into .jstc files. You can drop the files on the exe.");
            Console.WriteLine("Without a file it reads the newest log in %USERPROFILE%\\AppData\\LocalLow\\VRChat\\VRChat.");
            return 0;
        }
        else files.Add(args[i]);
    }

    if (files.Count == 0)
    {
        string? newest = NewestVRChatLog();
        if (newest == null)
        {
            Console.Error.WriteLine("Couldn't find a VRChat log. Pass the log path as an argument.");
            return 1;
        }
        files.Add(newest);
    }

    int worst = 0;
    foreach (string file in files)
    {
        int result;
        // One that can't be read or written mustn't stop the others.
        try
        {
            if (!File.Exists(file))
            {
                Console.Error.WriteLine($"Not found: {file}");
                result = 1;
            }
            else result = AcmiReader.IsAcmi(file) ? ConvertAcmi(file, outputFolder) : ConvertLog(file, outputFolder);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Couldn't convert {file}: {e.Message}");
            result = 1;
        }
        worst = worst == 1 || result == 1 ? 1 : Math.Max(worst, result);
    }
    return worst;
}

// Any game's, into a .jstc file beside it.
static int ConvertAcmi(string path, string? outputFolder)
{
    Console.WriteLine($"Reading {path}");
    using FileStream file = File.OpenRead(path);
    // Its own recordings have theirs beside them already, from the log, which is closer to what was recorded.
    WriteCompact(Conversion.FromAcmi(file, path), outputFolder ?? Path.GetDirectoryName(Path.GetFullPath(path))!, overwrite: false);
    return 0;
}

static int ConvertLog(string path, string? outputFolder)
{
    outputFolder ??= WindowIsOurs() ? Path.GetDirectoryName(Environment.ProcessPath) ?? Directory.GetCurrentDirectory() : Directory.GetCurrentDirectory();
    Console.WriteLine($"Reading {path}");
    LogReader.ReadResult result = LogReader.Read(LogReader.ReadLines(path));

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
            string acmiPath = Path.Combine(outputFolder, conversion.FileName);
            File.WriteAllBytes(acmiPath, conversion.Acmi!);
            Console.WriteLine($"Wrote {acmiPath}");
            WriteCompact(conversion, outputFolder);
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

static void WriteCompact(Conversion conversion, string outputFolder, bool overwrite = true)
{
    Directory.CreateDirectory(outputFolder);
    string path = Path.Combine(outputFolder, conversion.CompactFileName);
    for (int n = 2; !overwrite && File.Exists(path); n++) path = Path.Combine(outputFolder, $"{Path.GetFileNameWithoutExtension(conversion.CompactFileName)} ({n}){Recording.CompactExtension}");
    byte[] compact = conversion.Compact();
    File.WriteAllBytes(path, compact);
    Console.WriteLine($"Wrote {path} ({compact.Length / 1000f:F1} KB, for loading in the world from a URL)");
    Console.WriteLine($"  {conversion.Summary}");
}

// Whether the console window opened for this alone, as when files are dropped on the exe, and closes with it.
static bool WindowIsOurs()
{
    if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected) return false;
    try
    {
        return Native.GetConsoleProcessList(new uint[2], 2) == 1;
    }
    catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
    {
        return false;
    }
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

static class Native
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    public static extern uint GetConsoleProcessList(uint[] processes, uint count);
}
