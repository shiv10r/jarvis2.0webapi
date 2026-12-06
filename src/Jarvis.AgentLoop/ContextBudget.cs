using System.Text.RegularExpressions;
using Jarvis.Providers;

namespace Jarvis.AgentLoop;

/// <summary>
/// Keeps what one model call sends within a budget. The system prompt and the current request are never touched. The oldest earlier turns
/// go first; if that is not enough, old tool results are replaced by a short note, keeping the newest two. Tokens are estimated (about four
/// characters each), which is enough to stay clear of a provider's limit without a tokenizer.
/// </summary>
public static partial class ContextBudget
{
    private const int KeptToolResults = 2;

    public static int Estimate(string text) => (text.Length + 3) / 4;

    [GeneratedRegex("^<tool_output name=\"[A-Za-z0-9._-]*\">", RegexOptions.NonBacktracking)] private static partial Regex Opening();

    public static List<ChatMessage> Fit(IReadOnlyList<ChatMessage> messages, int maxTokens)
    {
        var kept = messages.ToList();
        var total = kept.Sum(m => Estimate(m.Content));
        var current = kept.FindLastIndex(m => m.Role == "user");
        while (total > maxTokens && current > 0)
        {
            var oldest = kept.FindIndex(m => m.Role is "user" or "assistant");
            if (oldest < 0 || oldest >= current) break;
            total -= Estimate(kept[oldest].Content);
            kept.RemoveAt(oldest);
            current--;
        }
        // The conversation must not open with an assistant turn: one provider refuses that.
        while (kept.FindIndex(m => m.Role is "user" or "assistant") is >= 0 and var first && first < current && kept[first].Role == "assistant")
        {
            kept.RemoveAt(first);
            current--;
        }
        var results = Enumerable.Range(0, kept.Count).Where(i => kept[i].Role == "tool").ToList();
        foreach (var i in results.Take(Math.Max(0, results.Count - KeptToolResults)))
        {
            if (total <= maxTokens) break;
            var opening = Opening().Match(kept[i].Content) is { Success: true } m ? m.Value : "<tool_output name=\"tool\">";
            var note = new ChatMessage("tool", opening + "\n[dropped to fit the context limit; ask again if you need it]\n</tool_output>");
            total += Estimate(note.Content) - Estimate(kept[i].Content);
            kept[i] = note;
        }
        return kept;
    }
}
