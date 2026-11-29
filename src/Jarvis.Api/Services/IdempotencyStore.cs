using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Jarvis.Api.Services;

public sealed record CachedResponse(int Status, string? ContentType, byte[] Body, string BodyHash,
    string? RetryAfter);

public sealed class IdempotencyStore
{
    private const int MaxEntries = 1000;
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    private sealed class Entry(string bodyHash, DateTimeOffset createdAt)
    {
        public string BodyHash = bodyHash;
        public CachedResponse? Response;
        public DateTimeOffset CreatedAt = createdAt;
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim[] _locks = new SemaphoreSlim[128];
    private readonly Func<DateTimeOffset> _now;

    public IdempotencyStore(Func<DateTimeOffset>? clock = null)
    {
        _now = clock ?? (() => DateTimeOffset.UtcNow);
        for (var i = 0; i < _locks.Length; i++) _locks[i] = new SemaphoreSlim(1, 1);
    }

    public static bool IsCacheable(int status) =>
        status is >= 200 and < 300 || status is >= 400 and < 500;

    public static string HashBody(byte[] body) => Convert.ToHexString(SHA256.HashData(body));

    public SemaphoreSlim LockFor(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return _locks[hash[0] % _locks.Length];
    }

    public bool HasDifferentBody(string key, string bodyHash)
    {
        Expire();
        return _entries.TryGetValue(key, out var entry) &&
               !string.Equals(entry.BodyHash, bodyHash, StringComparison.Ordinal);
    }

    public void Observe(string key, string bodyHash)
    {
        Expire();
        var entry = _entries.GetOrAdd(key, _ => new Entry(bodyHash, _now()));
        lock (entry) entry.BodyHash = bodyHash;
    }

    public bool TryGet(string key, string bodyHash, out CachedResponse response)
    {
        Expire();
        if (_entries.TryGetValue(key, out var entry))
        {
            lock (entry)
            {
                if (entry.Response is { } cached &&
                    string.Equals(entry.BodyHash, bodyHash, StringComparison.Ordinal))
                {
                    response = cached;
                    return true;
                }
            }
        }

        response = null!;
        return false;
    }

    public void Put(string key, CachedResponse response)
    {
        Expire();
        var entry = _entries.GetOrAdd(key, _ => new Entry(response.BodyHash, _now()));
        lock (entry)
        {
            entry.BodyHash = response.BodyHash;
            entry.Response = response;
        }

        while (_entries.Count > MaxEntries)
        {
            var oldest = _entries.OrderBy(x => x.Value.CreatedAt).Select(x => x.Key).FirstOrDefault();
            if (oldest is null) break;
            _entries.TryRemove(oldest, out _);
        }
    }

    private void Expire()
    {
        var now = _now();
        foreach (var pair in _entries)
        {
            lock (pair.Value)
            {
                if (now - pair.Value.CreatedAt > Ttl) _entries.TryRemove(pair.Key, out _);
            }
        }
    }
}
