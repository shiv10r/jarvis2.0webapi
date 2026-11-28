using System.Collections.Concurrent;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Hubs;
using Jarvis.Contracts;
using Jarvis.Providers;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Services;

/// <summary>Starts a run. The stub driver walks statuses; the agent driver runs the real loop.</summary>
public interface IRunDriver
{
    void Start(string runId, string? text);
    bool Stop(string runId);
}

/// <summary>Runs the agent loop for a run and turns its typed events into the agent-events.md envelopes (stored, then pushed to the run's hub group).</summary>
public sealed class AgentRunDriver(RunStore store, IHubContext<AgentHub> hub, ILlmProvider provider, Workspace workspace, ApprovalBroker approvals) : IRunDriver
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();

    public void Start(string runId, string? text)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10)); // a run never lives forever
        _running[runId] = cts;
        _ = Task.Run(() => RunAsync(runId, text ?? "", cts));
    }

    public bool Stop(string runId)
    {
        if (!_running.TryGetValue(runId, out var cts)) return false;
        cts.Cancel();
        return true;
    }

    private async Task RunAsync(string runId, string text, CancellationTokenSource cts)
    {
        var messageId = Ids.New("msg");
        var tools = ReadOnlyTools.Create(workspace);
        var loop = new AgentLoop.AgentLoop(provider, tools, DefaultPolicy.Decide,
            (ask, ct) => AskHumanAsync(runId, ask, ct), e => Handle(runId, messageId, e));
        try { await loop.RunAsync(text, cts.Token); }
        catch (OperationCanceledException)
        {
            SendStatus(runId, "cancelled", "button");
            Send(runId, "voice.state", new VoiceStateData("idle", null));
        }
        catch (Exception e)
        {
            Send(runId, "error", new ErrorData("internal_error", e.GetType().Name, false));
            SendStatus(runId, "failed", "internal_error");
        }
        finally { _running.TryRemove(runId, out _); cts.Dispose(); }
    }

    private void Handle(string runId, string messageId, LoopEvent e)
    {
        switch (e)
        {
            case RunStarted:
                SendStatus(runId, "running", null);
                Send(runId, "voice.state", new VoiceStateData("thinking", null));
                break;
            case ReplyDelta d:
                Send(runId, "reply.delta", new ReplyDeltaData(messageId, d.Text));
                break;
            case ToolStarted s:
                Send(runId, "tool.call", new ToolCallData(s.CallId, "started", Tool: s.Name, Tier: s.Tier));
                break;
            case ToolFinished f:
                Send(runId, "tool.call", new ToolCallData(f.CallId, "finished", Tool: f.Name, Ok: f.Ok, ResultSummary: f.Summary));
                break;
            case ToolDenied d:
                Send(runId, "tool.call", new ToolCallData(d.CallId, "denied", Tool: d.Name, Decision: new ToolDecision("deny", d.Reason, null)));
                break;
            case ReplyFinal r:
                Send(runId, "reply.final", new ReplyFinalData(messageId, Spoken(r.Text), r.Text, []));
                Send(runId, "voice.state", new VoiceStateData("idle", null));
                SendStatus(runId, "succeeded", null);
                break;
            case RunFailed x:
                Send(runId, "error", new ErrorData(x.Code, x.Message, x.Code is "provider_unavailable" or "timeout"));
                SendStatus(runId, "failed", x.Code);
                break;
        }
    }

    /// <summary>Asks the human: emits approval.requested, waits for the broker (decided through the hub with the nonce), then emits approval.resolved.</summary>
    private async Task<bool> AskHumanAsync(string runId, ApprovalNeeded ask, CancellationToken ct)
    {
        var ttl = TimeSpan.FromSeconds(120);
        var (id, nonce, decision) = approvals.Open(runId, ttl, ct);
        Send(runId, "approval.requested", new ApprovalRequestedData(id, ask.CallId, ask.CallId, nonce, "action", ask.Tier, null,
            $"Allow {ask.Name}?", $"Jarvis wants to run {ask.Name}. Allow it?", new Dictionary<string, object?> { ["tool"] = ask.Name, ["args"] = ask.ArgsJson },
            null, DateTimeOffset.UtcNow + ttl, ["any"], ["tap"]));
        Send(runId, "voice.state", new VoiceStateData("needs_confirm", id));
        var approved = await decision;
        Send(runId, "approval.resolved", new ApprovalResolvedData(id, approved ? "approved" : "denied", approved ? "tap" : null, null));
        return approved;
    }

    private static string Spoken(string markdown) =>
        System.Text.RegularExpressions.Regex.Replace(markdown, @"[`*_#>\[\]]", "").Trim();

    private void Send(string runId, string type, object data)
    {
        var env = store.Append(runId, type, data);
        if (env is not null) hub.Clients.Group(AgentHub.Group(runId)).SendAsync("event", env).GetAwaiter().GetResult();
    }

    private void SendStatus(string runId, string status, string? reason)
    {
        var env = store.AppendStatus(runId, status, reason); // also updates the run record
        if (env is not null) hub.Clients.Group(AgentHub.Group(runId)).SendAsync("event", env).GetAwaiter().GetResult();
    }
}
