namespace Jarvis.AgentLoop.Helpers;

/// <summary>Counts model tokens per provider per UTC day and says when a daily limit is reached. Thread-safe.</summary>
public sealed class UsageTracker(TimeProvider clock, IReadOnlyDictionary<string, int>? dailyTokenLimits = null)
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Provider, DateOnly Day), long> _totals = new();

    public void Record(string provider, int inputTokens, int outputTokens)
    {
        var add = (long)Math.Max(0, inputTokens) + Math.Max(0, outputTokens);
        var key = (provider, Today());
        lock (_gate) _totals[key] = _totals.GetValueOrDefault(key) + add;
    }

    public long TokensToday(string provider)
    {
        lock (_gate) return _totals.GetValueOrDefault((provider, Today()));
    }

    public bool IsOverLimit(string provider) =>
        dailyTokenLimits is not null && dailyTokenLimits.TryGetValue(provider, out var limit) && TokensToday(provider) >= limit;

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
