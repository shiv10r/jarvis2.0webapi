using System.Collections.Concurrent;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed class AuditStore
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();

    public void Add(AuditEntry entry) => _entries.Enqueue(entry);

    public IReadOnlyList<AuditEntry> List(string? runId, string? kind) =>
        _entries
            .Where(e => runId is null || e.RunId == runId)
            .Where(e => kind is null || e.Kind == kind)
            .OrderByDescending(e => e.At)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .ToList();

    public static AuditEntry Entry(string kind, AuditActor actor, string summary, string? runId = null,
        string? approvalId = null, Snapshot? restore = null, string? tool = null, string? tier = null,
        string? decision = null) =>
        new(Ids.New("aud"), DateTimeOffset.UtcNow, runId, actor, kind, tool, tier, decision, summary,
            approvalId, restore);
}
