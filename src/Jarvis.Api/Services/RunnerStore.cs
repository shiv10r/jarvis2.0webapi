using System.Collections.Concurrent;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed class RunnerStore
{
    private sealed class Entry(RunnerInfo info, string token)
    {
        public RunnerInfo Info = info;
        public readonly string Token = token;
        public readonly object Gate = new();
    }

    private readonly ConcurrentDictionary<string, Entry> _runners = new(StringComparer.Ordinal);

    public RunnerInfo Add(string name, string os, string version, bool online = true)
    {
        var id = Ids.New("rnr");
        var info = new RunnerInfo(id, name, os, online, DateTimeOffset.UtcNow, "lite");
        _runners[id] = new Entry(info, Secrets.Token("rnt"));
        return info;
    }

    public RunnerInfo? Get(string id)
    {
        if (!_runners.TryGetValue(id, out var e)) return null;
        lock (e.Gate) return e.Info;
    }

    public IReadOnlyList<RunnerInfo> List() =>
        _runners.Values.Select(e => { lock (e.Gate) return e.Info; })
            .OrderBy(r => r.Name, StringComparer.Ordinal).ToList();

    public bool Revoke(string id)
    {
        if (!_runners.TryGetValue(id, out var e)) return false;
        lock (e.Gate) e.Info = e.Info with { Online = false };
        return true;
    }

    public bool IsOnline(string id) => Get(id)?.Online == true;

    public string? TokenFor(string id) => _runners.TryGetValue(id, out var e) ? e.Token : null;
}
