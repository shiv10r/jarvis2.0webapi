namespace Jarvis.Providers.Live;

/// <summary>
/// Builds the provider chain from environment variable NAMES only. The values are read through the supplied function at call time
/// (never at construction, never stored in a field that can be printed). No key means no live provider: the fallback (offline or mock) answers.
/// </summary>
public static class ProviderRegistry
{
    public const string GroqKeyName = "GROQ_API_KEY";
    public const string GeminiKeyName = "GEMINI_API_KEY";

    /// <param name="fallbackWhenBusy">False for work that must see a busy model as an error (so it can wait and retry) instead of an offline answer.</param>
    public static ILlmProvider Build(Func<string, string?> env, HttpClient http, ILlmProvider fallback, ProviderRouterOptions? options = null, bool fallbackWhenBusy = true)
    {
        var chain = new List<ILlmProvider>();
        if (!string.IsNullOrWhiteSpace(env(GroqKeyName)))
        {
            // Several Groq models in a row: every model has its own free-tier limit, so when the best one is rate limited the next one answers.
            var catalog = ModelCatalog.ForGroq(http, () => env(GroqKeyName), env("Jarvis:GroqModel"));
            for (var rank = 0; rank < 3; rank++) chain.Add(new GroqProvider(http, () => env(GroqKeyName), catalog: catalog, rank: rank));
        }
        if (!string.IsNullOrWhiteSpace(env(GeminiKeyName))) chain.Add(new GeminiProvider(http, () => env(GeminiKeyName), catalog: ModelCatalog.ForGemini(http, () => env(GeminiKeyName), env("Jarvis:GeminiModel"))));
        if (chain.Count == 0) return fallback;
        if (fallbackWhenBusy) chain.Add(fallback); // when every live provider fails, the offline brain still answers
        return new ProviderRouter(chain, options);
    }

    /// <summary>Which live providers would be used, for a status line. Names only, never values.</summary>
    public static IReadOnlyList<string> Configured(Func<string, string?> env) =>
        new[] { (GroqKeyName, "groq"), (GeminiKeyName, "gemini") }.Where(p => !string.IsNullOrWhiteSpace(env(p.Item1))).Select(p => p.Item2).ToList();
}
