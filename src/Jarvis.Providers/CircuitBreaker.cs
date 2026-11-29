namespace Jarvis.Providers;

/// <summary>Per-provider breaker: opens after N consecutive failures, allows one probe after the open window.</summary>
public sealed class CircuitBreaker(int failureThreshold, TimeSpan openDuration, TimeProvider clock)
{
    private readonly object _gate = new();
    private int _failures;
    private DateTimeOffset? _openedAt;
    private bool _probing;

    public bool IsOpen
    {
        get { lock (_gate) return _openedAt is not null; }
    }

    public bool TryAcquire()
    {
        lock (_gate)
        {
            if (_openedAt is null) return true;
            if (clock.GetUtcNow() - _openedAt < openDuration || _probing) return false;
            _probing = true; // half-open: a single probe request
            return true;
        }
    }

    public void RecordSuccess()
    {
        lock (_gate) { _failures = 0; _openedAt = null; _probing = false; }
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            _failures++;
            if (_probing || _failures >= failureThreshold)
            {
                _openedAt = clock.GetUtcNow();
                _probing = false;
            }
        }
    }
}
