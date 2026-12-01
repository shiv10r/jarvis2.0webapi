using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

internal static class StepStateMachineTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS helpers: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL helpers: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        void Eq(StepState want, StepState got, string what) { if (want != got) throw new Exception($"{what}: want {want}, got {got}"); }

        var allowed = new[]
        {
            (StepState.Pending, StepEvent.Start, StepState.Running),
            (StepState.Pending, StepEvent.Skip, StepState.Skipped),
            (StepState.Pending, StepEvent.Cancel, StepState.Cancelled),
            (StepState.Running, StepEvent.RequestApproval, StepState.WaitingApproval),
            (StepState.Running, StepEvent.Succeed, StepState.Succeeded),
            (StepState.Running, StepEvent.Fail, StepState.Failed),
            (StepState.Running, StepEvent.Cancel, StepState.Cancelled),
            (StepState.WaitingApproval, StepEvent.Approve, StepState.Running),
            (StepState.WaitingApproval, StepEvent.Deny, StepState.Skipped),
            (StepState.WaitingApproval, StepEvent.Cancel, StepState.Cancelled),
            (StepState.Succeeded, StepEvent.Undo, StepState.Undone)
        };

        await T("every allowed transition", () =>
        {
            foreach (var (from, e, to) in allowed)
            {
                True(StepStateMachine.TryApply(from, e, out var actual), $"{from}+{e} refused");
                Eq(to, actual, $"{from}+{e}");
            }
            return Task.CompletedTask;
        });

        await T("every other (state, event) pair is refused and leaves the state unchanged", () =>
        {
            foreach (var from in Enum.GetValues<StepState>())
            foreach (var e in Enum.GetValues<StepEvent>())
            {
                if (allowed.Any(a => a.Item1 == from && a.Item2 == e)) continue;
                True(!StepStateMachine.TryApply(from, e, out var to), $"{from}+{e} was allowed");
                Eq(from, to, $"{from}+{e} changed state");
            }
            return Task.CompletedTask;
        });

        await T("terminal states are failed, skipped, cancelled, undone", () =>
        {
            var terminal = new[] { StepState.Failed, StepState.Skipped, StepState.Cancelled, StepState.Undone };
            foreach (var s in Enum.GetValues<StepState>())
                True(StepStateMachine.IsTerminal(s) == terminal.Contains(s), $"IsTerminal({s})");
            return Task.CompletedTask;
        });

        await T("succeeded is not terminal (it can be undone)", () =>
        {
            True(!StepStateMachine.IsTerminal(StepState.Succeeded), "succeeded was terminal");
            return Task.CompletedTask;
        });

        await T("full happy path ends undone", () =>
        {
            var state = StepState.Pending;
            foreach (var e in new[] { StepEvent.Start, StepEvent.RequestApproval, StepEvent.Approve, StepEvent.Succeed, StepEvent.Undo })
                True(StepStateMachine.TryApply(state, e, out state), $"{state}+{e} refused");
            Eq(StepState.Undone, state, "final state");
            return Task.CompletedTask;
        });

        return failed;
    }
}
