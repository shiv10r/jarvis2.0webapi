namespace Jarvis.Providers.Live;

/// <summary>
/// Builds the provider chain from environment variable NAMES only. The values are read through the supplied function at call time
/// (never at construction, never stored in a field that can be printed). No key means no live provider: the fallback (offline or mock) answers.
/// </summary>
public static class ProviderRegistry
{
    public const string GroqKeyName = "GROQ_API_KEY";
    public const string GeminiKeyName = "GEMINI_API_KEY";

    public static ILlmProvider Build(Func<string, string?> env, HttpClient http, ILlmProvider fallback, ProviderRouterOptions? options = null)
    {
        var chain = new List<ILlmProvider>();
        if (!string.IsNullOrWhiteSpace(env(GroqKeyName))) chain.Add(new GroqProvider(http, () => env(GroqKeyName), catalog: ModelCatalog.ForGroq(http, () => env(GroqKeyName), env("Jarvis:GroqModel"))));
        if (!string.IsNullOrWhiteSpace(env(GeminiKeyName))) chain.Add(new GeminiProvider(http, () => env(GeminiKeyName), catalog: ModelCatalog.ForGemini(http, () => env(GeminiKeyName), env("Jarvis:GeminiModel"))));
        if (chain.Count == 0) return fallback;
        chain.Add(fallback); // when every live provider fails, the offline brain still answers
        return new ProviderRouter(chain, options);
    }

    /// <summary>Which live providers would be used, for a status line. Names only, never values.</summary>
    public static IReadOnlyList<string> Configured(Func<string, string?> env) =>
        new[] { (GroqKeyName, "groq"), (GeminiKeyName, "gemini") }.Where(p => !string.IsNullOrWhiteSpace(env(p.Item1))).Select(p => p.Item2).ToList();
}
