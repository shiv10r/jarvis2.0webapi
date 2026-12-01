using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Providers.Live;

/// <summary>
/// Asks a provider which models it offers right now and picks a current one, so a retired model name (Groq and Google both retire models every few months)
/// never silently turns Jarvis into the offline brain again. The list is cached for 30 minutes; if the list call fails the last good pick is used, and if there is none
/// the provider's built-in default name is tried. An owner can pin a model with Jarvis:GroqModel or Jarvis:GeminiModel and nothing is looked up.
/// The key is sent only in the request header; nothing here logs a key or a response body.
/// </summary>
public sealed class ModelCatalog
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    private readonly Func<CancellationToken, Task<IReadOnlyList<string>>> _list;
    private readonly Func<IReadOnlyList<string>, IReadOnlyList<string>> _order;
    private readonly string? _pinned;
    private IReadOnlyList<string> _models = [];
    private DateTimeOffset _until = DateTimeOffset.MinValue;

    /// <param name="order">Best model first. A provider asks for the first, and a second provider object for the next one when the first is rate limited (each model has its own free limit).</param>
    public ModelCatalog(Func<CancellationToken, Task<IReadOnlyList<string>>> list, Func<IReadOnlyList<string>, IReadOnlyList<string>> order, string? pinned = null)
    {
        _list = list; _order = order; _pinned = string.IsNullOrWhiteSpace(pinned) ? null : pinned.Trim();
    }

    public ModelCatalog(Func<CancellationToken, Task<IReadOnlyList<string>>> list, Func<IReadOnlyList<string>, string?> pick, string? pinned = null)
        : this(list, ids => pick(ids) is { } m ? [m] : [], pinned) { }

    public async Task<string?> GetAsync(CancellationToken ct, int rank = 0)
    {
        if (_pinned is not null) return rank == 0 ? _pinned : null;
        if (_models.Count == 0 || DateTimeOffset.UtcNow >= _until)
        {
            try
            {
                var ordered = _order(await _list(ct));
                if (ordered.Count > 0) { _models = ordered; _until = DateTimeOffset.UtcNow + Fresh; }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* keep the last good list, if any */ }
        }
        return rank < _models.Count ? _models[rank] : null;
    }

    public static ModelCatalog ForGroq(HttpClient http, Func<string?> key, string? pinned, string baseUrl = "https://api.groq.com/openai/v1") =>
        new(ct => GroqIds(http, key, baseUrl, ct), ModelPicker.GroqChatRanked, pinned);

    public static ModelCatalog ForGroqSpeech(HttpClient http, Func<string?> key, string? pinned, string baseUrl = "https://api.groq.com/openai/v1") =>
        new(ct => GroqIds(http, key, baseUrl, ct), ModelPicker.GroqSpeech, pinned);

    public static ModelCatalog ForGemini(HttpClient http, Func<string?> key, string? pinned, string baseUrl = "https://generativelanguage.googleapis.com/v1beta") =>
        new(ct => GeminiIds(http, key, baseUrl, ct), ModelPicker.GeminiChat, pinned);

    private static async Task<IReadOnlyList<string>> GroqIds(HttpClient http, Func<string?> key, string baseUrl, CancellationToken ct)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
        msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key());
        using var res = await http.SendAsync(msg, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray().Select(m => m.TryGetProperty("id", out var id) ? id.GetString() : null).OfType<string>().ToList()
            : [];
    }

    private static async Task<IReadOnlyList<string>> GeminiIds(HttpClient http, Func<string?> key, string baseUrl, CancellationToken ct)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models?pageSize=1000");
        msg.Headers.TryAddWithoutValidation("x-goog-api-key", key());
        using var res = await http.SendAsync(msg, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
        var ids = new List<string>();
        foreach (var m in models.EnumerateArray())
        {
            if (!m.TryGetProperty("name", out var n) || n.GetString() is not { } name) continue;
            var canChat = m.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array
                && methods.EnumerateArray().Any(x => x.GetString() == "generateContent");
            if (canChat) ids.Add(name.StartsWith("models/", StringComparison.Ordinal) ? name["models/".Length..] : name);
        }
        return ids;
    }
}

/// <summary>Pure rules for choosing a model from a provider's list. Easy to test, and the one place to change when preferences change.</summary>
public static class ModelPicker
{
    private static readonly string[] GroqNotChat = ["whisper", "tts", "orpheus", "guard", "compound", "embed", "safeguard", "moderation", "playai"];
    private static readonly string[] GroqPreferred = ["openai/gpt-oss-120b", "openai/gpt-oss-20b"];

    public static string? GroqChat(IReadOnlyList<string> ids) => GroqChatRanked(ids).FirstOrDefault();

    /// <summary>Chat models, best first, at most four. Each Groq model has its own free-tier limit, so the next one is the fallback when the first is rate limited.</summary>
    public static IReadOnlyList<string> GroqChatRanked(IReadOnlyList<string> ids)
    {
        var chat = ids.Where(i => !GroqNotChat.Any(w => i.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        var ranked = new List<string>();
        foreach (var want in GroqPreferred) if (chat.FirstOrDefault(c => c.Equals(want, StringComparison.OrdinalIgnoreCase)) is { } hit) ranked.Add(hit);
        foreach (var rule in new Func<string, bool>[]
        {
            i => Regex.IsMatch(i, "llama-3\\.[13]-70b", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking),
            i => i.Contains("llama-4", StringComparison.OrdinalIgnoreCase),
            i => i.Contains("qwen", StringComparison.OrdinalIgnoreCase),
            i => i.Contains("llama", StringComparison.OrdinalIgnoreCase),
        })
            ranked.AddRange(chat.Where(rule).Where(i => !ranked.Contains(i)));
        ranked.AddRange(chat.OrderBy(i => i, StringComparer.Ordinal).Where(i => !ranked.Contains(i)));
        return ranked.Take(4).ToList();
    }

    public static string? GroqSpeech(IReadOnlyList<string> ids) =>
        ids.FirstOrDefault(i => i.Contains("orpheus", StringComparison.OrdinalIgnoreCase)) ?? ids.FirstOrDefault(i => i.Contains("tts", StringComparison.OrdinalIgnoreCase));

    private static readonly string[] GeminiSkip = ["lite", "image", "tts", "live", "audio", "embed", "exp", "thinking", "robotics", "computer", "customtools", "8b", "learnlm", "gemma", "nano"];

    /// <summary>The newest stable "flash" model (best free-tier balance of speed and quality), then a preview one, then a lite one.</summary>
    public static string? GeminiChat(IReadOnlyList<string> ids)
    {
        static double Version(string id)
        {
            var m = Regex.Match(id, "^gemini-(\\d+(?:\\.\\d+)?)-flash", RegexOptions.NonBacktracking);
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1;
        }
        string? Best(Func<string, bool> allow) => ids.Where(i => Version(i) >= 0 && allow(i)).OrderByDescending(Version).ThenBy(i => i.Length).FirstOrDefault();
        var clean = (string i) => !GeminiSkip.Any(w => i.Contains(w, StringComparison.OrdinalIgnoreCase));
        return Best(i => clean(i) && !i.Contains("preview", StringComparison.OrdinalIgnoreCase))
            ?? Best(clean)
            ?? Best(i => i.Contains("lite", StringComparison.OrdinalIgnoreCase) && !i.Contains("image", StringComparison.OrdinalIgnoreCase))
            ?? ids.FirstOrDefault(i => i.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase));
    }
}
