using System.Collections.Concurrent;
using Jarvis.Api.Hubs;
using Jarvis.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Services;

/// <summary>
/// Sending events. Everything stored is pushed in sequence order, including events other code stored (the stop route records "cancelled"):
/// a web client ignores anything older than what it has already seen, so a late push would be lost.
/// </summary>
public sealed partial class AgentRunDriver
{
    private sealed class Cursor { public int Seq; }

    private readonly ConcurrentDictionary<string, Cursor> _sent = new();

    private void Send(string runId, string type, object data)
    {
        if (store.Append(runId, type, data) is not null) Flush(runId);
    }

    private void Status(string runId, string status, string? reason)
    {
        var current = store.Get(runId)?.Status;
        if (current is null || RunStatus.IsTerminal(current)) { Flush(runId); return; } // the stop route may already have ended the run
        store.AppendStatus(runId, status, reason);
        Flush(runId);
    }

    private void Flush(string runId)
    {
        var cursor = _sent.GetOrAdd(runId, _ => new Cursor());
        lock (cursor)
        {
            foreach (var env in store.EventsAfter(runId, cursor.Seq))
            {
                hub.Clients.Group(AgentHub.Group(runId)).SendAsync("event", env).GetAwaiter().GetResult();
                cursor.Seq = env.Seq;
            }
        }
    }

    /// <summary>The run was cancelled: either the person stopped it, or it ran out of time. They are not the same thing and are not reported as such.</summary>
    private void EndCancelled(string runId)
    {
        Send(runId, "voice.state", new VoiceStateData("idle", null));
        if (_stopped.ContainsKey(runId)) { Status(runId, "cancelled", "stop"); return; }
        Send(runId, "error", new ErrorData("run_timeout", "The run took too long, so I stopped it.", true));
        Status(runId, "failed", "timeout");
    }
}
