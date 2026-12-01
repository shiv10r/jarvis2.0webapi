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
    private readonly Func<IReadOnlyList<string>, string?> _pick;
    private readonly string? _pinned;
    private string? _model;
    private DateTimeOffset _until = DateTimeOffset.MinValue;

    public ModelCatalog(Func<CancellationToken, Task<IReadOnlyList<string>>> list, Func<IReadOnlyList<string>, string?> pick, string? pinned = null)
    {
        _list = list; _pick = pick; _pinned = string.IsNullOrWhiteSpace(pinned) ? null : pinned.Trim();
    }

    public async Task<string?> GetAsync(CancellationToken ct)
    {
        if (_pinned is not null) return _pinned;
        if (_model is not null && DateTimeOffset.UtcNow < _until) return _model;
        try
        {
            var ids = await _list(ct);
            var picked = _pick(ids);
            if (picked is not null) { _model = picked; _until = DateTimeOffset.UtcNow + Fresh; }
            return picked ?? _model;
        }
        catch (OperationCanceledException) { throw; }
        catch { return _model; }
    }

    public static ModelCatalog ForGroq(HttpClient http, Func<string?> key, string? pinned, string baseUrl = "https://api.groq.com/openai/v1") =>
        new(ct => GroqIds(http, key, baseUrl, ct), ModelPicker.GroqChat, pinned);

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

    public static string? GroqChat(IReadOnlyList<string> ids)
    {
        var chat = ids.Where(i => !GroqNotChat.Any(w => i.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var want in GroqPreferred) if (chat.Contains(want, StringComparer.OrdinalIgnoreCase)) return chat.First(c => c.Equals(want, StringComparison.OrdinalIgnoreCase));
        return chat.FirstOrDefault(i => Regex.IsMatch(i, "llama-3\\.[13]-70b", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking))
            ?? chat.FirstOrDefault(i => i.Contains("llama-4", StringComparison.OrdinalIgnoreCase))
            ?? chat.FirstOrDefault(i => i.Contains("qwen", StringComparison.OrdinalIgnoreCase))
            ?? chat.FirstOrDefault(i => i.Contains("llama", StringComparison.OrdinalIgnoreCase))
            ?? chat.OrderBy(i => i, StringComparer.Ordinal).FirstOrDefault();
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
