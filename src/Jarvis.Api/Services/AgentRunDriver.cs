using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Hubs;
using Jarvis.Contracts;
using Jarvis.Providers;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Services;

/// <summary>Starts and stops a run. The stub walks statuses (used by project onboarding and the contract tests); the agent driver runs the real loop.</summary>
public interface IRunDriver
{
    void Start(string runId, string? text);
    bool Stop(string runId);
}

/// <summary>
/// Runs the agent loop for a run and turns its typed events into the agent-events.md envelopes (stored, then pushed to the run's hub group).
/// Approvals go through the secured ApprovalStore: the human decides with POST /api/v1/approvals/{id}/decision (nonce, proof, caller and device checks).
/// </summary>
public sealed partial class AgentRunDriver(RunStore store, IHubContext<AgentHub> hub, ILlmProvider provider, Workspace workspace, ApprovalStore approvals, AuditStore audit, ConversationStore memory, Mcp.McpToolSource mcp, IConfiguration config) : IRunDriver
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    private readonly PlanGuard _plans = new(); // what a test run looked like when the person approved it
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, bool>> _pushed = new(); // event numbers already delivered to clients, per run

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
        // A demo caller gets no tools at all: it must never read or write the owner's workspace.
        // Outside MCP tools (only those the owner listed, always asking first) join the built-in ones. If discovering them fails for ANY reason
        // the run goes on with the built-in tools only; a slow or broken outside server can never strand a run.
        IReadOnlyList<IAgentTool> tools = [];
        if (!store.IsDemoRun(runId))
        {
            var builtIn = ReadOnlyTools.Create(workspace).Concat(WriteTools.Create(workspace)).Concat(config.GetValue("Jarvis:EnableCodeTools", false) && store.Get(runId)?.Mode == "owner" ? CodeTools.Create(workspace, guard: _plans) : []).ToList(); // running code: off unless the owner switches it on, and then only in Owner mode (which a desktop alone can start)
            IReadOnlyList<IAgentTool> outside = [];
            try { outside = await mcp.GetToolsAsync(cts.Token); }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { /* stopped while loading: the loop below ends the run as cancelled */ }
            catch (Exception) { /* outside tools are optional */ }
            tools = builtIn.Concat(outside).ToList();
        }
        var loop = new AgentLoop.AgentLoop(provider, tools, DefaultPolicy.Decide,
            (ask, ct) => AskHumanAsync(runId, ask, ct), e => Handle(runId, messageId, e));
        var owner = store.OwnerOf(runId);
        var conversation = store.ConversationOf(runId);
        IReadOnlyList<ChatMessage> history = owner is null ? [] : memory.History(owner, conversation);
        try
        {
            var result = await loop.RunAsync(text, cts.Token, history);
            if (result.Succeeded && owner is not null) memory.AddTurn(owner, conversation, text, result.FinalText); // remembered only after a finished answer
        }
        catch (OperationCanceledException)
        {
            // The stop route records "cancelled" in the store but cannot push it; deliver everything the client has not seen yet.
            var seen = _pushed.GetOrAdd(runId, _ => new());
            foreach (var env in store.EventsAfter(runId, 0).Where(e => !seen.ContainsKey(e.Seq)))
                Push(runId, env);
            Send(runId, "voice.state", new VoiceStateData("idle", null));
            Status(runId, "cancelled", "stop"); // a no-op when the stop route already recorded it
        }
        catch (Exception e)
        {
            Send(runId, "error", new ErrorData("internal_error", e.GetType().Name, false));
            Status(runId, "failed", "internal_error");
        }
        finally { _running.TryRemove(runId, out _); _pushed.TryRemove(runId, out _); cts.Dispose(); }
    }

    private void Handle(string runId, string messageId, LoopEvent e)
    {
        switch (e)
        {
            case RunStarted:
                Status(runId, "running", null);
                Send(runId, "voice.state", new VoiceStateData("thinking", null));
                break;
            case ReplyDelta d:
                Send(runId, "reply.delta", new ReplyDeltaData(messageId, d.Text));
                break;
            case ToolStarted s:
                Send(runId, "tool.call", new ToolCallData(s.CallId, "started", Tool: s.Name, Tier: s.Tier));
                audit.Add(AuditStore.Entry("tool_call", new AuditActor("agent", "jarvis"), "started " + s.Name, runId, tool: s.Name, tier: s.Tier, decision: "allow"));
                break;
            case ToolFinished f:
                Send(runId, "tool.call", new ToolCallData(f.CallId, "finished", Tool: f.Name, Ok: f.Ok, ResultSummary: f.Summary));
                break;
            case ToolDenied d:
                Send(runId, "tool.call", new ToolCallData(d.CallId, "denied", Tool: d.Name, Decision: new ToolDecision("deny", d.Reason, null)));
                audit.Add(AuditStore.Entry("tool_call", new AuditActor("agent", "jarvis"), "denied " + d.Name + ": " + d.Reason, runId, tool: d.Name, decision: "deny"));
                break;
            case ReplyFinal r:
                Send(runId, "reply.final", new ReplyFinalData(messageId, Spoken(r.Text), r.Text, []));
                Send(runId, "voice.state", new VoiceStateData("idle", null));
                Status(runId, "succeeded", null);
                break;
            case RunFailed x:
                Send(runId, "error", new ErrorData(x.Code, x.Message, x.Code is "provider_unavailable" or "timeout"));
                Status(runId, "failed", x.Code);
                break;
        }
    }

    private async Task<bool> AskHumanAsync(string runId, ApprovalNeeded ask, CancellationToken ct)
    {
        if (ask.Name == "code.test") _plans.Record(ask.ArgsJson, CodePlan.Hash(workspace, ask.ArgsJson)); // the same moment the card is built
        var rec = approvals.Create(runId, ask.CallId, ask.Tier, $"Allow {ask.Name}?", $"Jarvis wants to run {ask.Name}. Allow it?",
            ApprovalPreview.Build(workspace, ask.Name, ask.ArgsJson), TimeSpan.FromSeconds(120),
            kind: ask.Tier == "T3" ? "pin" : "tap"); // the highest tier always needs the PIN, never just a tap
        Send(runId, "approval.requested", new ApprovalRequestedData(rec.Id, rec.CallId, rec.StepId, rec.Nonce, rec.Kind, rec.Tier, rec.Level,
            rec.Title, rec.Spoken, rec.Preview, rec.DryRun, rec.ExpiresAt, rec.AllowedDevices, rec.Remaining));
        Send(runId, "voice.state", new VoiceStateData("needs_confirm", rec.Id));
        var final = await approvals.WaitAsync(rec.Id, ct);
        // An approval is not enough on its own: the signed, single-use grant must also match this exact tool and these exact arguments.
        var approved = final == "approved" && approvals.VerifyGrant(rec.Id, ask.Name, ask.ArgsJson);
        Send(runId, "approval.resolved", new ApprovalResolvedData(rec.Id, final, approved ? "tap" : null, null));
        return approved;
    }

    [GeneratedRegex(@"[`*_#>\[\]]")] private static partial Regex Markup();
    private static string Spoken(string markdown) => Markup().Replace(markdown, "").Trim();

    private void Send(string runId, string type, object data)
    {
        var env = store.Append(runId, type, data);
        if (env is not null) Push(runId, env);
    }

    private void Push(string runId, EventEnvelope env)
    {
        hub.Clients.Group(AgentHub.Group(runId)).SendAsync("event", env).GetAwaiter().GetResult();
        _pushed.GetOrAdd(runId, _ => new())[env.Seq] = true;
    }

    private void Status(string runId, string status, string? reason)
    {
        var current = store.Get(runId)?.Status;
        if (current is null || RunStatus.IsTerminal(current)) return; // the stop route may already have ended the run
        var env = store.AppendStatus(runId, status, reason);
        if (env is not null) Push(runId, env);
    }
}
