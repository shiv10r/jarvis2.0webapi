using Jarvis.Api.Services;
using Jarvis.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Hubs;

/// <summary>
/// AgentHub (agent-events.md): JoinRun and LeaveRun. Events are read-only here; approvals and stop go through the secured REST routes.
/// Every join is checked: the caller must hold a valid token and be allowed to see that run.
/// </summary>
public sealed class AgentHub(RunStore store, IConfiguration config) : Hub
{
    public static string Group(string runId) => "run:" + runId;

    public override Task OnConnectedAsync()
    {
        // Refuse the connection itself when there is no valid caller (outside the local demo mode a token is required).
        if (Caller.From(Context.GetHttpContext()!, config) is null) { Context.Abort(); return Task.CompletedTask; }
        return base.OnConnectedAsync();
    }

    public async Task<JoinRunResult> JoinRun(string runId, int afterSeq)
    {
        var caller = Caller.From(Context.GetHttpContext()!, config);
        // "Not found" and "not yours" are the same answer, so a run id cannot be probed.
        if (caller is null || store.Get(runId) is null || !store.CanSee(runId, caller.UserId, caller.IsOwner)) throw new HubException("not_found");
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId));
        foreach (var env in store.EventsAfter(runId, afterSeq)) await Clients.Caller.SendAsync("event", env);
        return new JoinRunResult(true, store.LastSeq(runId));
    }

    public Task LeaveRun(string runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(runId));
}
