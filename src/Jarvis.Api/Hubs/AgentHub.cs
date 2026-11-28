using Jarvis.Api.Services;
using Jarvis.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Hubs;

/// <summary>AgentHub (agent-events.md). W1 skeleton: JoinRun and LeaveRun only; voice methods land with L2/L4.</summary>
public sealed class AgentHub(RunStore store, ApprovalBroker approvals, IServiceProvider services) : Hub
{
    public static string Group(string runId) => "run:" + runId;

    public async Task<JoinRunResult> JoinRun(string runId, int afterSeq)
    {
        if (store.Get(runId) is null) throw new HubException("not_found");
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId));
        foreach (var env in store.EventsAfter(runId, afterSeq)) await Clients.Caller.SendAsync("event", env);
        return new JoinRunResult(true, store.LastSeq(runId));
    }

    /// <summary>Decide a pending approval. Needs the approval id and its nonce; true only for the call that decided it. (Device and PIN proof arrive with the auth work.)</summary>
    public bool Decide(string runId, string approvalId, string nonce, string decision) =>
        approvals.BelongsTo(approvalId, runId) && approvals.Decide(approvalId, nonce, decision == "approve");

    public bool Stop(string runId, string reason) => services.GetRequiredService<IRunDriver>().Stop(runId);

    public Task LeaveRun(string runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(runId));
}
