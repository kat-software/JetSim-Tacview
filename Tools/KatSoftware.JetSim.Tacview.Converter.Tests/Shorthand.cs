namespace KatSoftware.JetSim.Tacview.Converter.Tests;

/// <summary>Text exports for tests, without what they don't care about, which is filled in as unknown or none.</summary>
internal static class Shorthand
{
    /// <summary>
    /// From "OBJ n, then 5 texts each; FRAMES n, then per vehicle 8 numbers; SPAWNS n, 11 each; HITS n", and then, all optional,
    /// EVENTS, WEAPONS, WSAMPLES and TRIM. The start is 2026-01-01 00:00 UTC.
    /// </summary>
    public static string Expand(string shorthand)
    {
        var tokens = new Queue<string>(shorthand.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var output = new List<string>("JSTV 1 REF 0 0 0 2026-01-01T00:00:00Z 0 -9.81 0 %00 %00 %00".Split(' '));
        void Take(int count) { for (int i = 0; i < count; i++) output.Add(tokens.Dequeue()); }
        int Section(string name)
        {
            output.Add(name);
            if (tokens.Count == 0 || tokens.Peek() != name)
            {
                output.Add("0");
                return 0;
            }
            tokens.Dequeue();
            Take(1);
            return int.Parse(output[^1]);
        }

        int vehicles = Section("OBJ");
        for (int v = 0; v < vehicles; v++)
        {
            Take(5);
            output.AddRange("%00 %00 %00 %00 0 0 0 0".Split(' '));
        }
        int frames = Section("FRAMES");
        for (int f = 0; f < frames; f++)
        {
            Take(1);
            for (int v = 0; v < vehicles; v++)
            {
                Take(8);
                output.AddRange(["-", "-"]);
            }
        }
        output.AddRange(["CHANGES", "0"]);
        int spawns = Section("SPAWNS");
        for (int i = 0; i < spawns; i++)
        {
            Take(11);
            output.AddRange(["-1", "-1"]);
        }
        Take(5 * Section("HITS"));
        Take(5 * Section("EVENTS"));
        Take(18 * Section("WEAPONS"));
        Take(9 * Section("WSAMPLES"));
        if (tokens.Count > 0 && tokens.Peek() == "TRIM") Take(3);
        output.Add("END");
        return string.Join(' ', output);
    }
}
