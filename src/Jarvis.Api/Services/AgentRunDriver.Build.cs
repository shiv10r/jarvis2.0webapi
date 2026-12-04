using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Helpers;
using Jarvis.AgentLoop.Workflows;
using Jarvis.Contracts;
using Jarvis.Providers;

namespace Jarvis.Api.Services;

/// <summary>
/// Build mode: the workflow engine drives planner, coder, tester and reviewer. The coder is the normal agent loop with the same tools,
/// the same policy and the same approvals as Ask mode; the workflow adds order and checks, never permission.
/// </summary>
public sealed partial class AgentRunDriver
{
    private async Task RunBuildAsync(string runId, string text, string messageId, CancellationTokenSource cts)
    {
        try
        {
            Status(runId, "running", null);
            Send(runId, "voice.state", new VoiceStateData("thinking", null));
            var tools = await ToolsForAsync(runId, cts.Token);
            var policy = PolicyFor(runId); // one policy for the whole build, so the no-approval write limit covers the run, not each step
            var roles = new LlmWorkflowRoles(MeteredFor(runId), workspace, (task, ct) => CodeStepAsync(runId, messageId, tools, policy, task, ct),
                config["Jarvis:Models:Planner"], config["Jarvis:Models:Reviewer"]);
            var state = workflows.Load(runId) ?? WorkflowState.New(runId, text);
            if (state.Plan is not null) PublishPlan(runId, state.Plan); // a continued run shows its plan again
            WorkflowState? live = state;
            var engine = new WorkflowEngine(roles, workflows, (plan, ct) => ApprovePlanAsync(runId, plan, ct), step => PublishStep(runId, live!, step));
            var done = await engine.RunAsync(state, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            FinishBuild(runId, messageId, text, done);
        }
        catch (OperationCanceledException)
        {
            var seen = _pushed.GetOrAdd(runId, _ => new());
            foreach (var env in store.EventsAfter(runId, 0).Where(e => !seen.ContainsKey(e.Seq))) Push(runId, env);
            Send(runId, "voice.state", new VoiceStateData("idle", null));
            Status(runId, "cancelled", "stop");
        }
        catch (Exception e)
        {
            Send(runId, "error", new ErrorData("internal_error", e.GetType().Name, false));
            Status(runId, "failed", "internal_error");
        }
        finally
        {
            _running.TryRemove(runId, out _); _pushed.TryRemove(runId, out _); _runFiles.TryRemove(runId, out _); _tainted.TryRemove(runId, out _);
            cts.Dispose();
        }
    }

    private async Task<CodeOutcome> CodeStepAsync(string runId, string messageId, IReadOnlyList<IAgentTool> tools,
        Func<ToolCall, IAgentTool, Jarvis.AgentLoop.PolicyDecision> policy, string task, CancellationToken ct)
    {
        RunFailed? failure = null;
        var loop = new AgentLoop.AgentLoop(MeteredFor(runId), tools, policy, (ask, token) => AskHumanAsync(runId, ask, token), e =>
        {
            // Only tool activity is shown: a coding step must not end the run or speak as if it were the final answer.
            if (e is ToolStarted or ToolFinished or ToolDenied) Handle(runId, messageId, e);
            else if (e is RunFailed f) failure = f;
        }, new AgentLoopOptions(PromptId: "workflow.coder@1", Model: config["Jarvis:Models:Coder"]));
        var result = await loop.RunAsync(task, ct);
        if (failure is { Code: ErrorCodes.ProviderUnavailable or ErrorCodes.Timeout }) throw new ProviderException(failure.Code, failure.Message); // the engine waits and tries again
        return new CodeOutcome(result.Succeeded, result.Succeeded ? result.FinalText : failure?.Message ?? "the coding step did not finish");
    }

    private Task<bool> ApprovePlanAsync(string runId, WorkflowPlan plan, CancellationToken ct)
    {
        PublishPlan(runId, plan);
        var args = System.Text.Json.JsonSerializer.Serialize(new { summary = plan.Summary, tasks = plan.Tasks.Select(t => new { t.Title, t.Files }) }, Json.Options);
        return AskHumanAsync(runId, new ApprovalNeeded("call_plan", "workflow.plan", "T2", "a plan with more than one step", args), ct);
    }

    private void PublishPlan(string runId, WorkflowPlan plan)
    {
        var data = new PlanProposedData("plan_" + runId, Jarvis.AgentLoop.Prompts.PromptRegistry.PlannerId, plan.Summary,
            plan.Tasks.Select((t, i) => new PlanStep("task_" + i, t.Title, "workflow", "T1", null, false)).ToList(), new PlanLimits(60, 0));
        if (store.Get(runId)?.Plan is not null) return; // sent once per run
        store.SetPlan(runId, data);
        Send(runId, "plan.proposed", data);
    }

    /// <summary>One entry per task: it stays "running" through code, test and review, and ends when the review passes or the run fails.</summary>
    private void PublishStep(string runId, WorkflowState state, WorkflowStep step)
    {
        if (step.Kind == PhaseKind.Plan)
        {
            if (state.Plan is not null) PublishPlan(runId, state.Plan);
            return;
        }
        var status = step.State switch
        {
            StepState.Cancelled => "cancelled",
            StepState.Succeeded when step.Kind == PhaseKind.Review => "succeeded",
            StepState.Failed when state.Status == WorkflowStatus.Failed => "failed",
            _ => "running",
        };
        var data = new StepUpdatedData("task_" + step.Task, status, DateTimeOffset.UtcNow, status == "running" ? null : DateTimeOffset.UtcNow,
            null, step.State == StepState.Failed ? step.Note : null, step.Kind.ToString().ToLowerInvariant(), step.Note);
        store.UpsertStep(runId, data);
        Send(runId, "plan.step.updated", data);
    }

    private void FinishBuild(string runId, string messageId, string text, WorkflowState done)
    {
        var tasks = done.Plan?.Tasks ?? [];
        if (done.Status == WorkflowStatus.Succeeded)
        {
            var files = tasks.SelectMany(t => t.Files).Distinct().Take(20).ToList();
            var answer = $"Done. I built {done.Plan!.Summary.TrimEnd('.')} in {tasks.Count} step{(tasks.Count == 1 ? "" : "s")}. Files: {string.Join(", ", files)}";
            Send(runId, "reply.final", new ReplyFinalData(messageId, $"Done. It is ready to open.", answer, []));
            if (store.OwnerOf(runId) is { } owner) memory.AddTurn(owner, store.ConversationOf(runId), text, answer);
            Send(runId, "voice.state", new VoiceStateData("idle", null));
            Status(runId, "succeeded", null);
            return;
        }
        Send(runId, "voice.state", new VoiceStateData("idle", null));
        if (done.Status == WorkflowStatus.Cancelled) { Status(runId, "cancelled", done.Error); return; }
        var why = done.Error switch
        {
            "invalid_json" => "The model did not return a usable plan or review. Build mode needs a live model.",
            "checks_failed" => "The files still failed the checks after three tries: " + done.Feedback,
            "review_rejected" => done.Feedback,
            "code_failed" => "A coding step did not finish: " + done.Feedback,
            "step_limit" => "The build took too many steps.",
            _ => "The build stopped: " + done.Error,
        };
        Send(runId, "error", new ErrorData(done.Error ?? "internal_error", why, true));
        Status(runId, "failed", done.Error);
    }
}
