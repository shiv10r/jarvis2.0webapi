using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jarvis.Providers;

namespace Jarvis.AgentLoop;

/// <summary>
/// The brain used when no model key is configured. It is deterministic and does no network calls: it turns a few plain requests
/// ("list files", "read README.md", "search for TODO") into real tool calls and then summarises the tool output, so the whole
/// product (loop, policy, tools, events, screens) works end to end without a key. A real provider replaces it when keys exist.
/// </summary>
public sealed partial class OfflineProvider(bool modelsConfigured = false) : ILlmProvider
{
    public string Name => "offline";

    // Non-backtracking engine plus a short time limit: no input, however it is built, can make these patterns burn CPU (security review D-044).
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(250);
    private static readonly Regex ReadRx = new(@"\bread\s+(?:the\s+file\s+)?([\w./\\-]+)", Opts, Limit);
    private static readonly Regex SearchRx = new(@"\b(?:search|find|grep)\s+(?:for\s+)?[""']?([^""']+?)[""']?\s*$", Opts, Limit);
    private static readonly Regex WriteRx = new(@"\bwrite\s+(?:the\s+file\s+)?([\w./\\-]+)\s*[:=]\s*(.+)$", Opts | RegexOptions.Singleline, Limit);

    // "what do the docs say about X", "docs about X", "ask the docs about X": ranked passages with citations, no model needed.
    private static readonly Regex DocsRx = new(@"\b(?:docs?|documentation|notes)\s+(?:say\s+)?(?:about|on|for)\s+(.+?)\s*[?.!]*\s*$", Opts, Limit);
    private static readonly Regex RecallRx = new(@"\bwhat\s+did\s+i\s+(?:just\s+)?(?:ask|say)\b", Opts, Limit);

    private static Match Safe(Regex rx, string text)
    {
        try { return rx.Match(text); } catch (RegexMatchTimeoutException) { return Match.Empty; }
    }

    public const string Help =
        "I'm running without a model key, so I can only do simple things: list the files, read a file, or search the workspace. " +
        "Try \"list files\", \"read README.md\", \"search for TODO\" or \"write notes.txt: some text\" (that one asks you first). Set GROQ_API_KEY or GEMINI_API_KEY to talk to a real model.";

    /// <summary>Said when keys ARE set but every model failed (free-tier limits or an outage): the old "no key" text would be a lie.</summary>
    public const string Busy =
        "The AI models are busy or at their free limit right now, so I could not think about that one. Please try again in a minute. " +
        "Meanwhile I can still list files, read a file or search the workspace.";

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        var last = request.Messages[^1];
        if (last.Role == "tool")
        {
            foreach (var piece in Chunks("Here is what I found:\n" + Trim(Unwrap(last.Content), 1500))) { ct.ThrowIfCancellationRequested(); yield return piece; }
        }
        else
        {
            var users = request.Messages.Where(m => m.Role == "user").ToList();
            var text = users.LastOrDefault()?.Content ?? "";
            var call = Decide(text);
            if (call is not null) yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [call]);
            else if (users.Count > 1 && Safe(RecallRx, text).Success)
                foreach (var piece in Chunks("You asked: " + Trim(users[^2].Content, 300))) yield return piece; // memory, answered without a model
            else foreach (var piece in Chunks(modelsConfigured ? Busy : Help)) yield return piece;
        }
        yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord("offline", "offline", request.PromptId, 0, 0, 0m, 0, 0, false));
    }

    private static ToolCall? Decide(string text)
    {
        if (text.Length > 4000) return null; // belt and braces: the API caps the request text as well
        var write = Safe(WriteRx, text);
        if (write.Success) return Call("fs.write", new { path = write.Groups[1].Value, content = write.Groups[2].Value.Trim() });
        var docs = Safe(DocsRx, text);
        if (docs.Success) return Call("docs.search", new { query = docs.Groups[1].Value.Trim() });
        var read = Safe(ReadRx, text);
        if (read.Success) return Call("fs.read", new { path = read.Groups[1].Value });
        var search = Safe(SearchRx, text);
        if (search.Success) return Call("fs.search", new { query = search.Groups[1].Value.Trim() });
        var t = text.ToLowerInvariant();
        if (t.Contains("list") || t.Contains("files") || t.Contains("what's in") || t.Contains("what is in")) return Call("fs.list", new { path = "." });
        return null;
    }

    private static ToolCall Call(string name, object args) => new(name, JsonSerializer.SerializeToElement(args));
    private static IEnumerable<ProviderChunk> Chunks(string s) { for (var i = 0; i < s.Length; i += 40) yield return new ProviderChunk(ChunkKind.TextDelta, Text: s.Substring(i, Math.Min(40, s.Length - i))); }
    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "...";

    private static string Unwrap(string wrapped)
    {
        var open = wrapped.IndexOf('>');
        var close = wrapped.LastIndexOf("</tool_output>", StringComparison.Ordinal);
        return open >= 0 && close > open ? wrapped[(open + 1)..close].Trim() : wrapped;
    }
}
