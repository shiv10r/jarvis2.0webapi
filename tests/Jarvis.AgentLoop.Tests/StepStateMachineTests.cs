using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Every allowed step transition works, every other pair is refused. Returns the number of failures.</summary>
internal static class StepStateMachineTests
{
    private static readonly (StepState From, StepEvent E, StepState To)[] Allowed =
    [
        (StepState.Pending, StepEvent.Start, StepState.Running), (StepState.Pending, StepEvent.Skip, StepState.Skipped),
        (StepState.Pending, StepEvent.Cancel, StepState.Cancelled), (StepState.Running, StepEvent.RequestApproval, StepState.WaitingApproval),
        (StepState.Running, StepEvent.Succeed, StepState.Succeeded), (StepState.Running, StepEvent.Fail, StepState.Failed),
        (StepState.Running, StepEvent.Cancel, StepState.Cancelled), (StepState.WaitingApproval, StepEvent.Approve, StepState.Running),
        (StepState.WaitingApproval, StepEvent.Deny, StepState.Skipped), (StepState.WaitingApproval, StepEvent.Cancel, StepState.Cancelled),
        (StepState.Succeeded, StepEvent.Undo, StepState.Undone),
    ];

    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, bool ok, string why = "")
        {
            if (ok) Console.WriteLine($"PASS helpers: {name}");
            else { failed++; Console.WriteLine($"FAIL helpers: {name}: {why}"); }
        }

        foreach (var (from, e, to) in Allowed)
            T($"{from} + {e} -> {to}", StepStateMachine.TryApply(from, e, out var got) && got == to, $"got {got}");

        var refusedOk = true;
        var bad = "";
        foreach (var s in Enum.GetValues<StepState>())
            foreach (var e in Enum.GetValues<StepEvent>())
            {
                if (Allowed.Any(a => a.From == s && a.E == e)) continue;
                if (StepStateMachine.TryApply(s, e, out var to) || to != s) { refusedOk = false; bad = $"{s}+{e}"; }
            }
        T("every other (state, event) pair is refused and leaves the state unchanged", refusedOk, bad);

        T("terminal states are failed, skipped, cancelled, undone",
            Enum.GetValues<StepState>().Where(StepStateMachine.IsTerminal).OrderBy(s => s)
                .SequenceEqual([StepState.Failed, StepState.Skipped, StepState.Cancelled, StepState.Undone]));
        T("succeeded is not terminal (it can be undone)", !StepStateMachine.IsTerminal(StepState.Succeeded));

        var state = StepState.Pending;
        foreach (var e in new[] { StepEvent.Start, StepEvent.RequestApproval, StepEvent.Approve, StepEvent.Succeed, StepEvent.Undo })
            StepStateMachine.TryApply(state, e, out state);
        T("full happy path ends undone", state == StepState.Undone, state.ToString());
        return Task.FromResult(failed);
    }
}
