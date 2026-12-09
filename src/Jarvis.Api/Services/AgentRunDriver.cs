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
public sealed partial class AgentRunDriver(RunStore store, IHubContext<AgentHub> hub, ILlmProvider provider, Workspace workspace, ApprovalStore approvals, AuditStore audit, ConversationStore memory, Mcp.McpToolSource mcp, IConfiguration config, Jarvis.AgentLoop.Workflows.IWorkflowStore workflows, UndoStore undo, UsageLedger usage, MemoryBook notes, WorkflowModel workflowModel, WriteLedger ledger) : IRunDriver
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<string, List<string>> _runFiles = new(); // files written during a run, so the next turn can be told about them
    private readonly ConcurrentDictionary<string, HashSet<string>> _madeInConversation = new(); // files Jarvis created in a conversation: it may edit those again without a new approval
    private readonly TaintBook _taint = new(); // runs and conversations that have read the web or an outside tool: their writes ask
    private readonly ConcurrentDictionary<string, bool> _stopped = new(); // runs the person stopped (as opposed to running out of time)
    private readonly ConcurrentDictionary<string, PlanGuard> _plans = new(); // per run: what a test run or commit looked like on its approval card

    public void Start(string runId, string? text)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(store.Get(runId)?.Mode == "build" ? 30 : 10)); // a run never lives forever
        _running[runId] = cts;
        _ = Task.Run(() => RunAsync(runId, text ?? "", cts));
    }

    public bool Stop(string runId)
    {
        if (!_running.TryGetValue(runId, out var cts)) return false;
        _stopped[runId] = true;
        cts.Cancel();
        return true;
    }

    private async Task RunAsync(string runId, string text, CancellationTokenSource cts)
    {
        var messageId = Ids.New("msg");
        if (store.Get(runId)?.Mode == "build" && !store.IsDemoRun(runId)) { await RunBuildAsync(runId, text, messageId, cts); return; }
        var tools = await ToolsForAsync(runId, cts.Token);
        var policy = PolicyFor(runId);
        var loop = new AgentLoop.AgentLoop(MeteredFor(runId), tools, policy,
            (ask, ct) => AskHumanAsync(runId, ask, ct), e => Handle(runId, messageId, e), new AgentLoopOptions(Model: config["Jarvis:Models:Agent"], MaxContextTokens: ContextTokens(), Temperature: TemperatureFor("Agent")));
        var owner = store.OwnerOf(runId);
        var conversation = store.ConversationOf(runId);
        IReadOnlyList<ChatMessage> history = owner is null ? [] : memory.History(owner, conversation);
        try
        {
            var result = await loop.RunAsync(text, cts.Token, history);
            if (result.Succeeded && owner is not null)
            {
                var files = _runFiles.TryRemove(runId, out var l) ? l : [];
                var note = files.Count == 0 ? "" : "\n[Files I wrote in that turn: " + string.Join(", ", files.Take(20)) + "]"; // so a follow-up like "make it better" knows what "it" is
                memory.AddTurn(owner, conversation, text, result.FinalText + note); // remembered only after a finished answer
            }
        }
        catch (OperationCanceledException) { EndCancelled(runId); }
        catch (Exception e)
        {
            Send(runId, "error", new ErrorData("internal_error", e.GetType().Name, false));
            Status(runId, "failed", "internal_error");
        }
        finally { EndRun(runId, cts); }
    }

    private void EndRun(string runId, CancellationTokenSource cts)
    {
        Flush(runId);
        _running.TryRemove(runId, out _); _sent.TryRemove(runId, out _); _runFiles.TryRemove(runId, out _); _stopped.TryRemove(runId, out _);
        _taint.EndRun(runId);
        _plans.TryRemove(runId, out _);
        cts.Dispose();
    }

    // One guard per run, so another run asking for the same arguments cannot replace what this run's person was shown.
    private PlanGuard PlansFor(string runId) => _plans.GetOrAdd(runId, _ => new PlanGuard());

    private string? ConversationKey(string runId) => store.ConversationOf(runId) is { } c && store.OwnerOf(runId) is { } o ? o + "|" + c : null;

    /// <summary>The tools a run may use. Ask and Build mode share this, so neither can reach more than the other.</summary>
    private async Task<IReadOnlyList<IAgentTool>> ToolsForAsync(string runId, CancellationToken ct)
    {
        // A demo caller gets no tools at all: it must never read or write the owner's workspace.
        // Outside MCP tools (only those the owner listed, always asking first) join the built-in ones. If discovering them fails for ANY reason
        // the run goes on with the built-in tools only; a slow or broken outside server can never strand a run.
        if (store.IsDemoRun(runId)) return [];
        // With a local retrieval service configured, docs.search uses it (hybrid search); otherwise the built-in keyword search.
        var rag = RagSearchTool.TryCreate(workspace, config["Jarvis:RagUrl"], config["Jarvis:RagToken"], RagHttp);
        var builtIn = ReadOnlyTools.Create(workspace).Select(t => t.Spec.Name == "docs.search" && rag is not null ? rag : t).Concat(WriteTools.Create(workspace)).Concat(config.GetValue("Jarvis:EnableWeb", true) ? WebTools.Create(WebHttp) : []).Concat(config.GetValue("Jarvis:EnableCodeTools", false) && store.Get(runId)?.Mode == "owner" ? CodeTools.Create(workspace, guard: PlansFor(runId)) : []).ToList(); // running code: off unless the owner switches it on, and then only in Owner mode (which a desktop alone can start)
        IReadOnlyList<IAgentTool> outside = [];
        try { outside = await mcp.GetToolsAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* stopped while loading: the run ends as cancelled */ }
        catch (Exception) { /* outside tools are optional */ }
        // Every write remembers how the file looked, so the person can undo it.
        var undoable = builtIn.Select(t => t.Spec.Name == "fs.write" ? new UndoableWrite(t, workspace, undo, (snapshot, path) => RecordSnapshot(runId, snapshot, path), ledger) : t);
        // Long-term notes belong to the person who started the run. Saving or deleting one is T2, so it always asks.
        var memoryTools = store.OwnerOf(runId) is { } who ? MemoryTools.Create(notes, who) : [];
        var gitTools = config.GetValue("Jarvis:EnableGitTools", false) ? LocalGitTools.Create(workspace, guard: PlansFor(runId)) : []; // local only, off unless switched on; demo callers returned above
        return undoable.Concat(gitTools).Concat(memoryTools).Concat(outside).ToList();
    }

    // The owner asked that building should just happen: see WritePolicy for exactly when a write needs no approval and what switches that off
    // (a run that has read the web, code-like or config files, dot-folders). Everything else, and every other tool above read-only, follows the normal policy.
    private Func<ToolCall, IAgentTool, Jarvis.AgentLoop.PolicyDecision> PolicyFor(string runId)
    {
        var created = 0;
        return (call, tool) =>
        {
            if (tool.Spec.Name == "fs.write")
            {
                var path = PathOf(call);
                if (WritePolicy.AutoAllow(workspace, path, _taint.IsTainted(runId, ConversationKey(runId)), IsOwnFileInConversation(runId, path), created))
                {
                    created++;
                    return new Jarvis.AgentLoop.PolicyDecision(Verdict.Allow, "a plain web file in the workspace");
                }
            }
            return DefaultPolicy.Decide(call, tool);
        };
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
                if (f.Name.StartsWith("web.", StringComparison.Ordinal) || f.Name.StartsWith("mcp.", StringComparison.Ordinal)) _taint.Mark(runId, ConversationKey(runId)); // outside text may carry instructions meant for the model
                if (f.Ok && f.Name == "fs.write" && System.Text.RegularExpressions.Regex.Match(f.Summary, @"bytes to ([^\r\n]+)") is { Success: true } wrote) RememberWrite(runId, wrote.Groups[1].Value.Trim());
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
        var preview = await ApprovalPreview.BuildAsync(workspace, PlansFor(runId), ask.Name, ask.ArgsJson, ct);
        var rec = approvals.Create(runId, ask.CallId, ask.Tier, $"Allow {ask.Name}?", $"Jarvis wants to run {ask.Name}. Allow it?",
            preview, TimeSpan.FromSeconds(120),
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

    private static readonly HttpClient WebHttp = WebTools.CreateClient(); // read-only web research: public addresses only, no cookies, no redirects followed by the client itself

    private void RecordSnapshot(string runId, string snapshotId, string path)
    {
        var now = DateTimeOffset.UtcNow;
        var step = new StepUpdatedData(Ids.New("stp"), "succeeded", now, now, new Snapshot("files", snapshotId), null, "write", "wrote " + path);
        store.UpsertStep(runId, step);
        Send(runId, "plan.step.updated", step);
    }

    private int ContextTokens() => Math.Clamp(config.GetValue("Jarvis:Context:MaxTokens", 24_000), 1000, 200_000);

    private double? TemperatureFor(string role) => config.GetValue<double?>("Jarvis:Temperature:" + role);

    /// <summary>Every model call of a run is recorded and sent to the screen as a "usage" event.</summary>
    private ILlmProvider MeteredFor(string runId, ILlmProvider? model = null) => new MeteredProvider(model ?? provider, usage, runId, e => Send(runId, "usage",
        new UsageData(e.Provider, e.Model, e.PromptId, e.InputTokens, e.OutputTokens, (double)e.CostUsd, e.LatencyMs, e.FirstTokenMs, e.Failover)), new PriceTable(name => config[name]));

    private static readonly HttpClient RagHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };

    private static string Norm(string path) => path.Replace('\\', '/').Trim().ToLowerInvariant();

    private void RememberWrite(string runId, string path)
    {
        _runFiles.AddOrUpdate(runId, _ => [path], (_, l) => { lock (l) { if (!l.Contains(path)) l.Add(path); } return l; });
        if (store.ConversationOf(runId) is { } conv && store.OwnerOf(runId) is { } owner)
        {
            var set = _madeInConversation.GetOrAdd(owner + "|" + conv, _ => new HashSet<string>());
            lock (set) { if (set.Count < 200) set.Add(Norm(path)); }
        }
    }

    private static string? PathOf(ToolCall call) =>
        call.Args.ValueKind == System.Text.Json.JsonValueKind.Object && call.Args.TryGetProperty("path", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String ? p.GetString() : null;

    private bool IsOwnFileInConversation(string runId, string? path)
    {
        if (path is null || workspace.Resolve(path, out _) is not { } full) return false;
        var relative = Norm(Path.GetRelativePath(workspace.Root, full));
        // A file this very run wrote is Jarvis's own too: fixing it after a failed check or review must not ask again.
        if (_runFiles.TryGetValue(runId, out var mine))
            lock (mine) if (mine.Any(f => Norm(f) == relative)) return true;
        // A page Jarvis made in an earlier conversation, untouched since, is still Jarvis's own.
        if (File.Exists(full) && new FileInfo(full).Length <= 2_000_000 && ledger.Unchanged(workspace.Root, relative, File.ReadAllBytes(full))) return true;
        if (store.ConversationOf(runId) is not { } conv || store.OwnerOf(runId) is not { } owner) return false;
        if (!_madeInConversation.TryGetValue(owner + "|" + conv, out var set)) return false;
        lock (set) return set.Contains(relative);
    }

    private static string Spoken(string markdown) => SpokenText.For(markdown); // never reads code, tables or long lists aloud
}
