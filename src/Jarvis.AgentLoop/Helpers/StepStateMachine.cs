namespace Jarvis.AgentLoop.Helpers;

public enum StepState { Pending, Running, WaitingApproval, Succeeded, Failed, Skipped, Cancelled, Undone }

public enum StepEvent { Start, RequestApproval, Approve, Deny, Succeed, Fail, Skip, Cancel, Undo }

/// <summary>The allowed lifecycle of one plan step. Anything not listed is refused and leaves the state unchanged.</summary>
public static class StepStateMachine
{
    private static readonly Dictionary<(StepState, StepEvent), StepState> Allowed = new()
    {
        [(StepState.Pending, StepEvent.Start)] = StepState.Running,
        [(StepState.Pending, StepEvent.Skip)] = StepState.Skipped,
        [(StepState.Pending, StepEvent.Cancel)] = StepState.Cancelled,
        [(StepState.Running, StepEvent.RequestApproval)] = StepState.WaitingApproval,
        [(StepState.Running, StepEvent.Succeed)] = StepState.Succeeded,
        [(StepState.Running, StepEvent.Fail)] = StepState.Failed,
        [(StepState.Running, StepEvent.Cancel)] = StepState.Cancelled,
        [(StepState.WaitingApproval, StepEvent.Approve)] = StepState.Running,
        [(StepState.WaitingApproval, StepEvent.Deny)] = StepState.Skipped,
        [(StepState.WaitingApproval, StepEvent.Cancel)] = StepState.Cancelled,
        [(StepState.Succeeded, StepEvent.Undo)] = StepState.Undone,
    };

    public static bool TryApply(StepState from, StepEvent e, out StepState to)
    {
        if (Allowed.TryGetValue((from, e), out to)) return true;
        to = from;
        return false;
    }

    /// <summary>Succeeded is not terminal because it can still be undone.</summary>
    public static bool IsTerminal(StepState s) => s is StepState.Failed or StepState.Skipped or StepState.Cancelled or StepState.Undone;
}
