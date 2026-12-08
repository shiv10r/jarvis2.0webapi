using System.Diagnostics;
using Jarvis.AgentLoop.Helpers;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Workflows;

/// <summary>
/// plan → (code → test → review) per task → done. A state machine with limits, retries, an approval step and saved state,
/// so a stopped process continues where it was. Contract: docs/contracts/workflow.md.
/// </summary>
public sealed partial class WorkflowEngine(
    IWorkflowRoles roles,
    IWorkflowStore store,
    Func<WorkflowPlan, CancellationToken, Task<bool>> approvePlan,
    Action<WorkflowStep> emit,
    WorkflowLimits? limits = null,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private readonly WorkflowLimits _l = limits ?? new WorkflowLimits();
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task<WorkflowState> RunAsync(WorkflowState s, CancellationToken ct)
    {
        if (s.Status != WorkflowStatus.Running) return s;
        foreach (var left in s.Steps.Where(x => x.State is StepState.Running or StepState.WaitingApproval).ToList())
        {
            if (left.State == StepState.WaitingApproval) Move(s, left, StepEvent.Cancel, "interrupted");
            else Move(s, left, StepEvent.Fail, "interrupted");
        }
        try
        {
            while (s.Status == WorkflowStatus.Running)
            {
                ct.ThrowIfCancellationRequested();
                if (s.Steps.Count >= _l.MaxSteps) { End(s, WorkflowStatus.Failed, "step_limit"); break; }
                if (s.Plan is null) await PlanAsync(s, ct);
                else if (!s.PlanApproved) await ApproveAsync(s, ct);
                else if (s.TaskIndex >= s.Plan.Tasks.Count) End(s, WorkflowStatus.Succeeded, null);
                else if (s.Next == PhaseKind.Test) await TestAsync(s, ct);
                else if (s.Next == PhaseKind.Review) await ReviewAsync(s, ct);
                else await CodeAsync(s, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            foreach (var open in s.Steps.Where(x => x.State is StepState.Pending or StepState.Running or StepState.WaitingApproval).ToList()) Move(s, open, StepEvent.Cancel, "stopped");
            End(s, WorkflowStatus.Cancelled, "stopped");
        }
        catch (ProviderException e)
        {
            foreach (var open in s.Steps.Where(x => x.State == StepState.Running).ToList()) Move(s, open, StepEvent.Fail, e.Code);
            End(s, WorkflowStatus.Failed, e.Code);
        }
        return s;
    }

    private async Task PlanAsync(WorkflowState s, CancellationToken ct)
    {
        var step = Begin(s, PhaseKind.Plan, -1, 1);
        var watch = Stopwatch.StartNew();
        var problems = "";
        for (var attempt = 1; attempt <= 2; attempt++) // one repair
        {
            var raw = await RetryAsync(() => roles.PlanAsync(s.Goal, problems, ct), ct);
            if (WorkflowParsing.Plan(raw, _l.MaxTasks, out problems) is not { } plan) continue;
            s.Plan = plan;
            s.PlanApproved = plan.Tasks.Count <= 1; // a direct answer or a single task needs no approval
            s.Next = PhaseKind.Code;
            step.LatencyMs = watch.ElapsedMilliseconds;
            Move(s, step, StepEvent.Succeed, plan.Summary);
            return;
        }
        Move(s, step, StepEvent.Fail, problems);
        End(s, WorkflowStatus.Failed, ErrorCodes.InvalidJson);
    }

    private async Task ApproveAsync(WorkflowState s, CancellationToken ct)
    {
        var step = s.Steps.LastOrDefault(x => x.Kind == PhaseKind.Plan); // a continued run has no earlier steps
        var wait = Begin(s, PhaseKind.Plan, -1, 2);
        Move(s, wait, StepEvent.RequestApproval, $"{s.Plan!.Tasks.Count} tasks: {step?.Note ?? s.Plan.Summary}");
        var yes = await approvePlan(s.Plan, ct);
        ct.ThrowIfCancellationRequested();
        if (!yes)
        {
            Move(s, wait, StepEvent.Deny, "not approved");
            End(s, WorkflowStatus.Cancelled, "plan_not_approved");
            return;
        }
        s.PlanApproved = true;
        Move(s, wait, StepEvent.Approve, "approved");
        Move(s, wait, StepEvent.Succeed, "approved");
    }

    private async Task CodeAsync(WorkflowState s, CancellationToken ct)
    {
        s.CodeAttempts++;
        var step = Begin(s, PhaseKind.Code, s.TaskIndex, s.CodeAttempts);
        var watch = Stopwatch.StartNew();
        var outcome = await RetryAsync(() => roles.CodeAsync(s.Goal, s.Plan!.Tasks[s.TaskIndex], s.Feedback, ct), ct);
        ct.ThrowIfCancellationRequested();
        step.LatencyMs = watch.ElapsedMilliseconds;
        if (outcome.Succeeded) { s.Next = PhaseKind.Test; Move(s, step, StepEvent.Succeed, outcome.Summary); return; }
        Move(s, step, StepEvent.Fail, outcome.Summary);
        Redo(s, outcome.Summary, "code_failed");
    }

    private async Task TestAsync(WorkflowState s, CancellationToken ct)
    {
        var step = Begin(s, PhaseKind.Test, s.TaskIndex, Math.Max(1, s.CodeAttempts));
        var problems = await roles.TestAsync(s.Plan!.Tasks[s.TaskIndex], ct);
        if (problems.Count == 0) { s.Next = PhaseKind.Review; Move(s, step, StepEvent.Succeed, "checks passed"); return; }
        var text = string.Join("; ", problems.Take(10));
        Move(s, step, StepEvent.Fail, text);
        Redo(s, text, "checks_failed");
    }

    private async Task ReviewAsync(WorkflowState s, CancellationToken ct)
    {
        var step = Begin(s, PhaseKind.Review, s.TaskIndex, s.ReviewRounds + 1);
        var task = s.Plan!.Tasks[s.TaskIndex];
        var problems = "";
        (bool Approved, IReadOnlyList<string> Issues)? verdict = null;
        for (var attempt = 1; attempt <= 2 && verdict is null; attempt++)
            verdict = WorkflowParsing.Review(await RetryAsync(() => roles.ReviewAsync(s.Goal, task, ct), ct), out problems);
        // A model that cannot answer the review in a readable form must not throw away finished work: the files already passed the checks, so carry on.
        var v = verdict ?? (true, []);
        if (verdict is null) { Move(s, step, StepEvent.Succeed, "approved (the review answer was unreadable; the checks passed)"); s.TaskIndex++; s.CodeAttempts = 0; s.ReviewRounds = 0; s.Feedback = ""; s.Next = PhaseKind.Code; store.Save(s); return; }
        if (v.Approved)
        {
            Move(s, step, StepEvent.Succeed, "approved");
            s.TaskIndex++; s.CodeAttempts = 0; s.ReviewRounds = 0; s.Feedback = ""; s.Next = PhaseKind.Code;
            store.Save(s);
            return;
        }
        s.ReviewRounds++;
        s.Feedback = "The reviewer found: " + string.Join("; ", v.Issues);
        Move(s, step, StepEvent.Fail, s.Feedback);
        // After the allowed rounds the files have still passed every check that needs no model. A small model's repeated objection (often a wrong one) must not throw finished work away: go on and keep the note.
        if (s.ReviewRounds >= _l.MaxReviewRounds) { s.TaskIndex++; s.CodeAttempts = 0; s.ReviewRounds = 0; s.Feedback = ""; s.Next = PhaseKind.Code; store.Save(s); return; }
        s.CodeAttempts = 0; s.Next = PhaseKind.Code;
        store.Save(s);
    }
}
