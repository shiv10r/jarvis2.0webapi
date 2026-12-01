namespace Jarvis.AgentLoop.Helpers;

public sealed class UsageTracker(TimeProvider clock, IReadOnlyDictionary<string, int>? dailyTokenLimits = null)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (DateOnly Day, int Tokens)> _tokens = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, int> _limits = dailyTokenLimits is null
        ? new Dictionary<string, int>()
        : new Dictionary<string, int>(dailyTokenLimits, StringComparer.Ordinal);

    public void Record(string provider, int inputTokens, int outputTokens)
    {
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var added = (long)Math.Max(0, inputTokens) + Math.Max(0, outputTokens);
        lock (_gate)
        {
            var current = _tokens.TryGetValue(provider, out var entry) && entry.Day == day ? entry.Tokens : 0;
            _tokens[provider] = (day, (int)Math.Min((long)current + added, int.MaxValue));
        }
    }

    public int TokensToday(string provider)
    {
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        lock (_gate) return TokensTodayLocked(provider, day);
    }

    public bool IsOverLimit(string provider)
    {
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        lock (_gate) return _limits.TryGetValue(provider, out var limit) && TokensTodayLocked(provider, day) >= limit;
    }

    private int TokensTodayLocked(string provider, DateOnly day) =>
        _tokens.TryGetValue(provider, out var entry) && entry.Day == day ? entry.Tokens : 0;
}
