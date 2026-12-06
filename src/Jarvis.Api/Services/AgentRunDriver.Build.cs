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
        WorkflowState? state = null;
        try
        {
            Status(runId, "running", null);
            Send(runId, "voice.state", new VoiceStateData("thinking", null));
            var tools = await ToolsForAsync(runId, cts.Token);
            var policy = PolicyFor(runId); // one policy for the whole build, so the no-approval write limit covers the run, not each step
            var step = 0; // keeps tool call ids unique across the coding steps of one run
            var roles = new LlmWorkflowRoles(MeteredFor(runId, workflowModel.Provider), workspace,
                (task, ct) => CodeStepAsync(runId, messageId, tools, policy, $"s{++step}_", task, ct), config["Jarvis:Models:Planner"], config["Jarvis:Models:Reviewer"], TemperatureFor("Planner"), TemperatureFor("Reviewer"));
            state = workflows.Load(runId) ?? WorkflowState.New(runId, text);
            state.Owner ??= store.OwnerOf(runId);
            if (state.Plan is not null) ShowProgress(runId, state); // a continued run shows its plan and what is already done
            var live = state;
            var engine = new WorkflowEngine(roles, workflows, (plan, ct) => ApprovePlanAsync(runId, plan, ct), s => PublishStep(runId, live, s));
            var done = await engine.RunAsync(state, cts.Token);
            if (done.Status != WorkflowStatus.Succeeded) CloseTask(runId, done);
            cts.Token.ThrowIfCancellationRequested();
            FinishBuild(runId, messageId, text, done);
        }
        catch (OperationCanceledException)
        {
            if (state is { Status: WorkflowStatus.Running }) CloseTask(runId, state);
            EndCancelled(runId);
        }
        catch (Exception e)
        {
            if (state is not null)
            {
                (state.Status, state.Error) = (WorkflowStatus.Failed, "internal_error");
                workflows.Save(state);
                CloseTask(runId, state);
            }
            Send(runId, "error", new ErrorData("internal_error", e.GetType().Name, false));
            Status(runId, "failed", "internal_error");
        }
        finally { EndRun(runId, cts); }
    }

    private async Task<CodeOutcome> CodeStepAsync(string runId, string messageId, IReadOnlyList<IAgentTool> tools,
        Func<ToolCall, IAgentTool, Jarvis.AgentLoop.PolicyDecision> policy, string idPrefix, string task, CancellationToken ct)
    {
        RunFailed? failure = null;
        var loop = new AgentLoop.AgentLoop(MeteredFor(runId, workflowModel.Provider), tools, policy, (ask, token) => AskHumanAsync(runId, ask, token), e =>
        {
            // Only tool activity is shown: a coding step must not end the run or speak as if it were the final answer.
            if (e is ToolStarted or ToolFinished or ToolDenied) Handle(runId, messageId, e);
            else if (e is RunFailed f) failure = f;
        }, new AgentLoopOptions(PromptId: "workflow.coder@1", Model: config["Jarvis:Models:Coder"], CallIdPrefix: idPrefix, MaxContextTokens: ContextTokens(), Temperature: TemperatureFor("Coder")));
        var result = await loop.RunAsync(task, ct);
        if (failure is { Code: ErrorCodes.ProviderUnavailable or ErrorCodes.Timeout }) throw new ProviderException(failure.Code, failure.Message); // the engine waits and tries again
        return new CodeOutcome(result.Succeeded, result.Succeeded ? result.FinalText : failure?.Message ?? "the coding step did not finish");
    }

    private Task<bool> ApprovePlanAsync(string runId, WorkflowPlan plan, CancellationToken ct)
    {
        PublishPlan(runId, plan);
        // The plan itself grants nothing: every file write still follows its own policy. So by default the person sees the plan and the build goes on;
        // Jarvis:Build:ConfirmPlan=true asks for one tap before a plan with several steps.
        if (!config.GetValue("Jarvis:Build:ConfirmPlan", false)) return Task.FromResult(true);
        var args =System.Text.Json.JsonSerializer.Serialize(new { summary = plan.Summary, tasks = plan.Tasks.Select(t => new { t.Title, t.Files }) }, Json.Options);
        return AskHumanAsync(runId, new ApprovalNeeded("call_plan", "workflow.plan", "T2", "a plan with more than one step", args), ct);
    }

    private void PublishPlan(string runId, WorkflowPlan plan)
    {
        if (plan.Tasks.Count == 0 || store.Get(runId)?.Plan is not null) return; // nothing to show for a direct answer; sent once per run
        var data = new PlanProposedData("plan_" + runId, Jarvis.AgentLoop.Prompts.PromptRegistry.PlannerId, plan.Summary,
            plan.Tasks.Select((t, i) => new PlanStep("task_" + i, t.Title, "workflow", "T1", null, false)).ToList(), new PlanLimits(60, 0));
        store.SetPlan(runId, data);
        Send(runId, "plan.proposed", data);
    }

    private void ShowProgress(string runId, WorkflowState state)
    {
        PublishPlan(runId, state.Plan!);
        for (var i = 0; i < state.TaskIndex && i < state.Plan!.Tasks.Count; i++) PublishTask(runId, i, "succeeded", "review", "done earlier", null);
    }

    /// <summary>One entry per task: it stays "running" through code, test and review, and ends when the review passes or the run ends.</summary>
    private void PublishStep(string runId, WorkflowState state, WorkflowStep step)
    {
        if (step.Kind == PhaseKind.Plan)
        {
            if (state.Plan is not null) PublishPlan(runId, state.Plan);
            return;
        }
        if (step.State == StepState.Cancelled) return; // CloseTask reports how the task ended
        var status = step.State == StepState.Succeeded && step.Kind == PhaseKind.Review ? "succeeded" : "running";
        PublishTask(runId, step.Task, status, step.Kind.ToString().ToLowerInvariant(), step.Note,
            step.State == StepState.Failed ? new StepError("tool_failed", step.Note) : null);
    }

    /// <summary>The task that was in progress when a run failed or stopped is closed, so the screen never shows it as still running.</summary>
    private void CloseTask(string runId, WorkflowState state)
    {
        if (state.Plan is null || !state.PlanApproved || state.TaskIndex >= state.Plan.Tasks.Count) return;
        var failed = state.Status == WorkflowStatus.Failed;
        var why = string.IsNullOrEmpty(state.Feedback) ? state.Error ?? "stopped" : state.Feedback;
        var phase = state.Steps.LastOrDefault(s => s.Task == state.TaskIndex)?.Kind.ToString().ToLowerInvariant() ?? "code";
        PublishTask(runId, state.TaskIndex, failed ? "failed" : "skipped", phase, failed ? why : "stopped", failed ? new StepError("tool_failed", why) : null);
    }

    private void PublishTask(string runId, int task, string status, string phase, string note, StepError? error)
    {
        var now = DateTimeOffset.UtcNow;
        var data = new StepUpdatedData("task_" + task, status, now, status == "running" ? null : now, null, error, phase, note);
        store.UpsertStep(runId, data);
        Send(runId, "plan.step.updated", data);
    }

    private void FinishBuild(string runId, string messageId, string text, WorkflowState done)
    {
        var tasks = done.Plan?.Tasks ?? [];
        if (done.Status == WorkflowStatus.Succeeded && tasks.Count == 0 && done.Plan?.Reply is { Length: > 0 } direct)
        {
            Send(runId, "reply.final", new ReplyFinalData(messageId, direct, direct, []));
            if (store.OwnerOf(runId) is { } asker) memory.AddTurn(asker, store.ConversationOf(runId), text, direct);
            Send(runId, "voice.state", new VoiceStateData("idle", null));
            Status(runId, "succeeded", null);
            return;
        }
        if (done.Status == WorkflowStatus.Succeeded)
        {
            var files = tasks.SelectMany(t => t.Files).Distinct().Take(20).ToList();
            var answer = $"Done. I built {done.Plan!.Summary.TrimEnd('.')} in {tasks.Count} step{(tasks.Count == 1 ? "" : "s")}. Files: {string.Join(", ", files)}";
            Send(runId, "reply.final", new ReplyFinalData(messageId, "Done. It is ready to open.", answer, []));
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
            ErrorCodes.ProviderUnavailable or ErrorCodes.Timeout => "The model is busy or unavailable. Continue the build in a moment.",
            _ => "The build stopped: " + done.Error,
        };
        Send(runId, "error", new ErrorData(done.Error ?? "internal_error", why, true));
        Status(runId, "failed", done.Error);
    }
}
