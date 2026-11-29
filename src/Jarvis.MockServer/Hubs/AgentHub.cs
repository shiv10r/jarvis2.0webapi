using System.Text.Json;
using Jarvis.MockServer.Services;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.MockServer.Hubs;

public sealed class AgentHub(ScenarioRunner runner) : Hub
{
    public Task<JoinResult> JoinRun(string runId, int afterSeq)
    {
        var session = runner.Get(runId) ?? throw new HubException("not_found");
        Groups.AddToGroupAsync(Context.ConnectionId, "run:" + runId);
        foreach (var env in session.EventsAfter(afterSeq))
            Clients.Caller.SendAsync("event", env);
        return Task.FromResult(new JoinResult(true, session.LastSeq));
    }

    public Task LeaveRun(string runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, "run:" + runId);

    public Task<AcceptResult> StartUtterance(JsonElement body) => Task.FromResult(new AcceptResult(true));
    public Task SendAudioChunk(string utteranceId, int index, string base64) => Task.CompletedTask;
    public Task<UtteranceResult> EndUtterance(string utteranceId)
    {
        foreach (var s in runner.ActiveRuns()) s.SignalUtteranceEnd(utteranceId);
        return Task.FromResult(new UtteranceResult(utteranceId));
    }
    public Task CancelUtterance(string utteranceId) => Task.CompletedTask;
    public Task BargeIn(string? runId)
    {
        if (!string.IsNullOrEmpty(runId)) runner.Get(runId)?.SignalStop("barge_in");
        return Task.CompletedTask;
    }
    public Task Stop(string runId, string? reason)
    {
        runner.Get(runId)?.SignalStop(reason ?? "button");
        return Task.CompletedTask;
    }
    public async Task<object> Decide(string approvalId, JsonElement body)
    {
        foreach (var s in runner.ActiveRuns())
        {
            var result = await s.SubmitDecision(approvalId, body);
            if (result.Handled) return result.Body ?? new { status = "error" };
        }
        return new { status = "not_found" };
    }
}

public sealed record JoinResult(bool Joined, int LastSeq);
public sealed record AcceptResult(bool Accepted);
public sealed record UtteranceResult(string UtteranceId);
