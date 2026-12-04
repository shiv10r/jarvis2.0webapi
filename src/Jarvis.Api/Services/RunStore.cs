using System.Collections.Concurrent;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

/// <summary>In-memory run and event store (W1 skeleton; Jarvis.Data replaces it). Registered as a singleton.</summary>
public sealed class RunStore
{
    private sealed class Entry(RunDetail detail)
    {
        public RunDetail Detail = detail;
        public bool Cancelled;
        public readonly List<EventEnvelope> Events = [];
        public readonly object Gate = new();
    }

    private readonly ConcurrentDictionary<string, Entry> _runs = new();

    private readonly ConcurrentDictionary<string, (string UserId, bool Demo)> _owners = new();

    private readonly IRunArchive? _archive;

    /// <param name="archive">Where finished runs are kept so history survives a restart; null keeps everything in memory only.</param>
    public RunStore(IRunArchive? archive = null, ILogger? log = null)
    {
        _archive = archive;
        _log = log;
        if (archive is null) return;
        foreach (var a in archive.LoadAll().OrderBy(a => a.Detail.CreatedAt))
        {
            var entry = new Entry(a.Detail) { Cancelled = a.Detail.Status == RunStatus.Cancelled };
            entry.Events.AddRange(a.Events);
            _runs[a.Detail.Id] = entry;
            if (a.OwnerId is not null) _owners[a.Detail.Id] = (a.OwnerId, a.Demo);
        }
    }

    /// <summary>Writes a finished run to the archive. A disk problem must never break a run, so failures are swallowed.</summary>
    private void Persist(string id)
    {
        if (_archive is null || !_runs.TryGetValue(id, out var e)) return;
        // One save at a time, with the snapshot taken INSIDE the save lock: two near-simultaneous saves (the final status and a late
        // voice event) can never write in the wrong order, so the file always ends up holding the newest state.
        lock (_persistGate)
        {
            ArchivedRun snapshot;
            lock (e.Gate)
            {
                if (!RunStatus.IsTerminal(e.Detail.Status)) return; // only finished runs are archived
                var owner = _owners.TryGetValue(id, out var o) ? o : default;
                snapshot = new ArchivedRun(e.Detail, [.. e.Events.Select(RunArchiveRedaction.Redact)], owner.UserId, owner.Demo);
            }
            // A disk problem must never break a run. It is logged (the error type only, never run content) so it is not invisible.
            try { _archive.Save(snapshot); }
            catch (Exception ex) { _log?.LogWarning("could not save a finished run to the archive ({Error})", ex.GetType().Name); }
        }
    }

    private readonly object _persistGate = new();
    private readonly ILogger? _log;

    /// <summary>Records who started the run. A run nobody recorded (system runs) is visible to the owner role only.</summary>
    public void SetOwner(string runId, string userId, bool demo) => _owners[runId] = (userId, demo);
    /// <summary>The user who started the run, or null for a system run.</summary>
    public string? OwnerOf(string runId) => _owners.TryGetValue(runId, out var o) ? o.UserId : null;

    private readonly ConcurrentDictionary<string, string> _conversations = new();
    public void SetConversation(string runId, string conversationId) => _conversations[runId] = conversationId;
    public string? ConversationOf(string runId) => _conversations.TryGetValue(runId, out var c) ? c : null;

    public bool IsDemoRun(string runId) => _owners.TryGetValue(runId, out var o) && o.Demo;

    /// <summary>The owner role can see every run; anyone else only the runs they started.</summary>
    public bool CanSee(string runId, string userId, bool isOwnerRole) => isOwnerRole || (_owners.TryGetValue(runId, out var o) && o.UserId == userId);

    public RunDetail Create(CreateRunRequest req)
    {
        var id = Ids.NewRun();
        var title = req.Input!.Kind == "text" ? Truncate(req.Input.Text!, 60) : "Voice request";
        var d = new RunDetail(id, req.ProjectId, req.Mode, RunStatus.Queued, title, DateTimeOffset.UtcNow, null, null, null, [], null);
        _runs[id] = new Entry(d);
        EvictOldFinished();
        return d;
    }

    /// <summary>The store is in memory, so it is capped: when there are more than MaxRuns, the oldest FINISHED runs are dropped. Running runs are never dropped.</summary>
    public const int MaxRuns = 500;

    private void EvictOldFinished()
    {
        var excess = _runs.Count - MaxRuns;
        if (excess <= 0) return;
        var victims = _runs.Where(kv => { lock (kv.Value.Gate) return RunStatus.IsTerminal(kv.Value.Detail.Status); })
            .OrderBy(kv => kv.Value.Detail.CreatedAt).Take(excess).Select(kv => kv.Key).ToList();
        foreach (var v in victims) { _runs.TryRemove(v, out _); _owners.TryRemove(v, out _); _conversations.TryRemove(v, out _); _archive?.Delete(v); }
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
        EventEnvelope env;
        lock (e.Gate)
        {
            var d = e.Detail;
            if (e.Cancelled || RunStatus.IsTerminal(d.Status)) return null; // ended runs never change again
            var terminal = RunStatus.IsTerminal(status);
            e.Detail = d with { Status = status, EndedAt = terminal ? DateTimeOffset.UtcNow : null };
            env = EventEnvelope.Create(EventTypes.RunStatus, id, e.Events.Count + 1,
                new RunStatusData(status, d.Mode, d.ProjectId, reason));
            e.Events.Add(env);
        }
        Persist(id); // a no-op until the run is finished
        return env;
    }

    /// <summary>All runs, newest first, optionally filtered.</summary>
    public IReadOnlyList<RunDetail> List(string? projectId, string? status)
    {
        var all = _runs.Values.Select(e => { lock (e.Gate) return e.Detail; });
        if (projectId is not null) all = all.Where(r => r.ProjectId == projectId);
        if (status is not null) all = all.Where(r => r.Status == status);
        return all.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _retried = new();

    /// <summary>True once per run: two requests to continue the same run start only one new build.</summary>
    public bool TryClaimRetry(string id) => _retried.TryAdd(id, true);

    public void SetPlan(string id, PlanProposedData plan)
    {
        if (!_runs.TryGetValue(id, out var e)) return;
        lock (e.Gate) e.Detail = e.Detail with { Plan = plan };
    }

    /// <summary>Adds or replaces a step by id (the agent loop and undo use this).</summary>
    public bool UpsertStep(string id, StepUpdatedData step)
    {
        if (!_runs.TryGetValue(id, out var e)) return false;
        lock (e.Gate)
        {
            var steps = e.Detail.Steps.Where(x => x.StepId != step.StepId).Append(step).ToList();
            e.Detail = e.Detail with { Steps = steps };
            return true;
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

    /// <summary>Appends any event to the run (seq assigned under lock) and returns the envelope.</summary>
    public EventEnvelope? Append(string id, string type, object data)
    {
        if (!_runs.TryGetValue(id, out var e)) return null;
        EventEnvelope env;
        lock (e.Gate)
        {
            env = EventEnvelope.Create(type, id, e.Events.Count + 1, data);
            e.Events.Add(env);
        }
        Persist(id); // late events after the final status (voice idle) are kept too
        return env;
    }

    public bool Cancel(string id)
    {
        if (!_runs.TryGetValue(id, out var e)) return false;
        lock (e.Gate)
        {
            if (e.Cancelled || RunStatus.IsTerminal(e.Detail.Status)) return false;
            e.Cancelled = true;
            e.Detail = e.Detail with { Status = RunStatus.Cancelled, EndedAt = DateTimeOffset.UtcNow };
            e.Events.Add(EventEnvelope.Create(EventTypes.RunStatus, id, e.Events.Count + 1,
                new RunStatusData(RunStatus.Cancelled, e.Detail.Mode, e.Detail.ProjectId, "stop")));
        }
        Persist(id);
        return true;
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];
}
