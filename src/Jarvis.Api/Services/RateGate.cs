namespace Jarvis.Api.Services;

/// <summary>
/// A small fixed-window limiter (no packages). Each key (a caller) may take `limit` actions per window; the rest are told how long to wait.
/// Used to stop one token from starting runs, and so model calls, faster than a person could.
/// </summary>
public sealed class RateGate(Func<DateTimeOffset>? clock = null)
{
    private sealed class Window { public DateTimeOffset Start; public int Count; }

    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>Takes `cost` units (default 1) from the key's allowance for this window. A cost larger than what is left is refused whole.</summary>
    public bool TryTake(string key, int limit, TimeSpan window, out int retryAfterSeconds, int cost = 1)
    {
        retryAfterSeconds = 0;
        var now = _now();
        lock (_gate)
        {
            if (_windows.Count > 10_000) // forget finished windows so a flood of keys cannot grow this forever
                foreach (var stale in _windows.Where(kv => now - kv.Value.Start >= window).Select(kv => kv.Key).ToList()) _windows.Remove(stale);

            if (!_windows.TryGetValue(key, out var w) || now - w.Start >= window)
                _windows[key] = w = new Window { Start = now };
            if (w.Count + cost > limit)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((w.Start + window - now).TotalSeconds));
                return false;
            }
            w.Count += cost;
            return true;
        }
    }
}
