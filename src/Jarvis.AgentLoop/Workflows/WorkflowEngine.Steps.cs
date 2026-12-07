using Jarvis.AgentLoop.Helpers;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Workflows;

public sealed partial class WorkflowEngine
{
    private WorkflowStep Begin(WorkflowState s, PhaseKind kind, int task, int attempt)
    {
        var step = new WorkflowStep { Id = $"step_{s.Steps.Count + 1}", Kind = kind, Task = task, Attempt = attempt };
        s.Steps.Add(step);
        Move(s, step, StepEvent.Start, "");
        return step;
    }

    private void Move(WorkflowState s, WorkflowStep step, StepEvent e, string note)
    {
        if (!StepStateMachine.TryApply(step.State, e, out var to)) return; // a refused transition changes nothing
        step.State = to;
        step.Note = note.Length <= 600 ? note : note[..600];
        store.Save(s);
        emit(step);
    }

    private void End(WorkflowState s, WorkflowStatus status, string? error)
    {
        s.Status = status;
        s.Error = error;
        store.Save(s);
    }

    /// <summary>Sends the problems back to the coder, or ends the run when the attempts are used up.</summary>
    private void Redo(WorkflowState s, string problems, string error)
    {
        s.Feedback = problems;
        s.Next = PhaseKind.Code;
        if (s.CodeAttempts >= _l.MaxCodeAttempts) End(s, WorkflowStatus.Failed, error);
        else store.Save(s);
    }

    private async Task<T> RetryAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await call(); }
            catch (ProviderException e) when (attempt < _l.ModelTries && e.Code is ErrorCodes.ProviderUnavailable or ErrorCodes.Timeout)
            {
                // Free model tiers limit by the minute, so a short wait is not enough: 5 s, 10 s, 20 s, 30 s (about a minute in all).
                await _delay(TimeSpan.FromSeconds(Math.Min(30, 5 * Math.Pow(2, attempt - 1))), ct);
            }
        }
    }
}
