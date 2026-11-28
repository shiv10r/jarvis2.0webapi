using System.Collections.Concurrent;

namespace Jarvis.Api.Services;

public sealed record CachedResponse(int Status, string? ContentType, byte[] Body);

public sealed class IdempotencyStore
{
    private readonly ConcurrentDictionary<string, CachedResponse> _responses = new(StringComparer.Ordinal);

    public bool TryGet(string key, out CachedResponse response) => _responses.TryGetValue(key, out response!);

    public void Put(string key, CachedResponse response) => _responses.TryAdd(key, response);
}
