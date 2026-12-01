namespace Jarvis.AgentLoop.Helpers;

public static class TranscriptFilter
{
    public static string Clean(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return "";
        var trimmed = transcript.Trim();
        if (trimmed.Take(2).Count(c => !char.IsWhiteSpace(c)) < 2) return "";

        var normalized = trimmed.ToLowerInvariant().TrimEnd('.', ',', ' ');
        if (normalized is "thanks for watching" or "thank you for watching" or "subtitles by the amara.org community" or "you" or "bye") return "";

        var words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var streak = 0;
        for (var i = 0; i < words.Length; i++)
        {
            streak = i > 0 && string.Equals(words[i], words[i - 1], StringComparison.OrdinalIgnoreCase) ? streak + 1 : 1;
            if (streak >= 5) return "";
        }
        return trimmed;
    }
}
