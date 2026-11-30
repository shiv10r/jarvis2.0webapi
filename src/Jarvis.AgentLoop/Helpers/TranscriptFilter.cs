namespace Jarvis.AgentLoop.Helpers;

/// <summary>Drops the filler that speech-to-text models invent on silence ("thanks for watching", one word looping).</summary>
public static class TranscriptFilter
{
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal)
    {
        "thanks for watching", "thank you for watching", "subtitles by the amara.org community", "you", "bye",
    };

    public static string Clean(string? transcript)
    {
        var text = (transcript ?? "").Trim();
        if (text.Replace(" ", "").Length < 2) return "";
        if (Fillers.Contains(text.ToLowerInvariant().TrimEnd('.', ',', ' '))) return "";
        return RepeatsInARow(text, 5) ? "" : text;
    }

    private static bool RepeatsInARow(string text, int limit)
    {
        string? last = null;
        var run = 0;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            run = string.Equals(word, last, StringComparison.OrdinalIgnoreCase) ? run + 1 : 1;
            last = word;
            if (run >= limit) return true;
        }
        return false;
    }
}
