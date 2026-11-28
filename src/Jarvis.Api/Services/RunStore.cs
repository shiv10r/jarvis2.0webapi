using System.Collections.Concurrent;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

/// <summary>In-memory run and event store (W1 skeleton; Jarvis.Data replaces it). Registered as a singleton.</summary>
public sealed class RunStore
{
    private sealed class Entry(RunDetail detail)
    {
        public RunDetail Detail = detail;
        public readonly List<EventEnvelope> Events = [];
        public readonly object Gate = new();
    }

    private readonly ConcurrentDictionary<string, Entry> _runs = new();

    public RunDetail Create(CreateRunRequest req)
    {
        var id = Ids.NewRun();
        var title = req.Input!.Kind == "text" ? Truncate(req.Input.Text!, 60) : "Voice request";
        var d = new RunDetail(id, req.ProjectId, req.Mode, RunStatus.Queued, title, DateTimeOffset.UtcNow, null, null, null, [], null);
        _runs[id] = new Entry(d);
        return d;
    }

    public RunDetail? Get(string id)
    {
        if (!_runs.TryGetValue(id, out var e)) return null;
        lock (e.Gate) return e.Detail;
    }

    /// <summary>Appends a run.status event, updates the run and returns the envelope (seq assigned under lock).</summary>
    public EventEnvelope? AppendStatus(string id, string status, string? reason = null)
    {
        if (!_runs.TryGetValue(id, out var e)) return null;
        lock (e.Gate)
        {
            var d = e.Detail;
            var terminal = status is RunStatus.Succeeded or RunStatus.Failed or RunStatus.Cancelled;
            e.Detail = d with { Status = status, EndedAt = terminal ? DateTimeOffset.UtcNow : null };
            var env = EventEnvelope.Create(EventTypes.RunStatus, id, e.Events.Count + 1,
                new RunStatusData(status, d.Mode, d.ProjectId, reason));
            e.Events.Add(env);
            return env;
        }
    }

    /// <summary>Appends any event to the run (seq assigned under lock) and returns the envelope.</summary>
    public EventEnvelope? Append(string id, string type, object data)
    {
        if (!_runs.TryGetValue(id, out var e)) return null;
        lock (e.Gate)
        {
            var env = EventEnvelope.Create(type, id, e.Events.Count + 1, data);
            e.Events.Add(env);
            return env;
        }
    }

    public IReadOnlyList<EventEnvelope> EventsAfter(string id, int afterSeq)
    {
        if (!_runs.TryGetValue(id, out var e)) return [];
        lock (e.Gate) return e.Events.Where(x => x.Seq > afterSeq).ToList();
    }

    public int LastSeq(string id)
    {
        if (!_runs.TryGetValue(id, out var e)) return 0;
        lock (e.Gate) return e.Events.Count;
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];
}
