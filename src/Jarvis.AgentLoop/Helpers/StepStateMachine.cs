namespace Jarvis.AgentLoop.Helpers;

public enum StepState
{
    Pending,
    Running,
    WaitingApproval,
    Succeeded,
    Failed,
    Skipped,
    Cancelled,
    Undone
}

public enum StepEvent
{
    Start,
    RequestApproval,
    Approve,
    Deny,
    Succeed,
    Fail,
    Skip,
    Cancel,
    Undo
}

public static class StepStateMachine
{
    public static bool TryApply(StepState from, StepEvent e, out StepState to)
    {
        switch (from, e)
        {
            case (StepState.Pending, StepEvent.Start): to = StepState.Running; return true;
            case (StepState.Pending, StepEvent.Skip): to = StepState.Skipped; return true;
            case (StepState.Pending, StepEvent.Cancel): to = StepState.Cancelled; return true;
            case (StepState.Running, StepEvent.RequestApproval): to = StepState.WaitingApproval; return true;
            case (StepState.Running, StepEvent.Succeed): to = StepState.Succeeded; return true;
            case (StepState.Running, StepEvent.Fail): to = StepState.Failed; return true;
            case (StepState.Running, StepEvent.Cancel): to = StepState.Cancelled; return true;
            case (StepState.WaitingApproval, StepEvent.Approve): to = StepState.Running; return true;
            case (StepState.WaitingApproval, StepEvent.Deny): to = StepState.Skipped; return true;
            case (StepState.WaitingApproval, StepEvent.Cancel): to = StepState.Cancelled; return true;
            case (StepState.Succeeded, StepEvent.Undo): to = StepState.Undone; return true;
            default: to = from; return false;
        }
    }

    public static bool IsTerminal(StepState s) =>
        s is StepState.Failed or StepState.Skipped or StepState.Cancelled or StepState.Undone;
}
