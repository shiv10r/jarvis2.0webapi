using System.Collections.Concurrent;

namespace Jarvis.Api.Services;

/// <summary>
/// Which runs and conversations have read untrusted outside text (the web, an outside tool). The conversation stays marked because its
/// memory carries that text into the next run. A new conversation starts clean.
/// </summary>
public sealed class TaintBook
{
    private readonly ConcurrentDictionary<string, bool> _runs = new();
    private readonly ConcurrentDictionary<string, bool> _conversations = new();

    public void Mark(string runId, string? conversation)
    {
        _runs[runId] = true;
        if (conversation is not null) _conversations[conversation] = true;
    }

    public bool IsTainted(string runId, string? conversation) => _runs.ContainsKey(runId) || (conversation is not null && _conversations.ContainsKey(conversation));

    public void EndRun(string runId) => _runs.TryRemove(runId, out _);
}
