using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed class PairingStore
{
    private sealed class CodeEntry(string code, DateTimeOffset expiresAt)
    {
        public readonly string Code = code;
        public readonly DateTimeOffset ExpiresAt = expiresAt;
    }

    private sealed class Failures
    {
        public int Count;
        public DateTimeOffset? LockUntil;
    }

    private readonly ConcurrentDictionary<string, CodeEntry> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Failures> _failures = new(StringComparer.Ordinal);

    public PairingCodeResponse? Issue(string host, string key, out int retryAfter)
    {
        retryAfter = 0;
        if (IsLocked(key, out retryAfter)) return null;
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        while (!_codes.TryAdd(code, new CodeEntry(code, DateTimeOffset.UtcNow.AddMinutes(10))))
            code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var payload = "jarvis://pair?c=" + code + "&h=" + Uri.EscapeDataString(host);
        return new PairingCodeResponse(code, payload, DateTimeOffset.UtcNow.AddMinutes(10));
    }

    public bool TryConsume(string? code, string key, out string? error, out int retryAfter)
    {
        error = null;
        retryAfter = 0;
        if (IsLocked(key, out retryAfter)) { error = "rate_limited"; return false; }
        if (!string.IsNullOrWhiteSpace(code) && _codes.TryRemove(code, out var entry))
        {
            if (entry.ExpiresAt > DateTimeOffset.UtcNow) return true;
            error = "expired";
            return false;
        }

        var failures = _failures.GetOrAdd(key, _ => new Failures());
        failures.Count++;
        if (failures.Count >= 5)
        {
            failures.LockUntil = DateTimeOffset.UtcNow.AddMinutes(15);
            error = "rate_limited";
            retryAfter = 900;
            return false;
        }

        error = "invalid";
        return false;
    }

    private bool IsLocked(string key, out int retryAfter)
    {
        retryAfter = 0;
        if (!_failures.TryGetValue(key, out var failures) || failures.LockUntil is not { } until) return false;
        var remaining = until - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero) { failures.LockUntil = null; failures.Count = 0; return false; }
        retryAfter = (int)Math.Ceiling(remaining.TotalSeconds);
        return true;
    }
}
