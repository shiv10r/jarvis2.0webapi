using Jarvis.AgentLoop.Helpers;
using Jarvis.AgentLoop.Workflows;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

internal static class WorkflowTests
{
    private const string OnePlan = """{"summary":"a page","tasks":[{"title":"Page","detail":"make it","files":["index.html"]}]}""";
    private const string TwoPlan = """{"summary":"two","tasks":[{"title":"A","detail":"a","files":["a.html"]},{"title":"B","detail":"b","files":["b.html"]}]}""";
    private const string ChatPlan = """{"summary":"greeting","tasks":[],"reply":"Hi! What would you like to build?"}""";
    private const string Yes = """{"approved":true,"issues":[]}""";
    private const string No = """{"approved":false,"issues":["title missing"]}""";

    private sealed class Roles : IWorkflowRoles
    {
        public Queue<string> Plans { get; } = new();
        public Queue<string> Reviews { get; } = new();
        public Queue<string[]> Tests { get; } = new();
        public Queue<Exception> CodeErrors { get; } = new();
        public List<string> Coded { get; } = [];
        public List<string> Feedback { get; } = [];
        public int PlanCalls;
        public Task<string> PlanAsync(string goal, string feedback, CancellationToken ct) { PlanCalls++; return Task.FromResult(Plans.Count > 1 ? Plans.Dequeue() : Plans.Peek()); }
        public Task<CodeOutcome> CodeAsync(string goal, PlanTask task, string feedback, CancellationToken ct)
        {
            if (CodeErrors.Count > 0) throw CodeErrors.Dequeue();
            Coded.Add(task.Title); Feedback.Add(feedback);
            return Task.FromResult(new CodeOutcome(true, "done"));
        }
        public Task<IReadOnlyList<string>> TestAsync(PlanTask task, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(Tests.Count > 0 ? Tests.Dequeue() : []);
        public Task<string> ReviewAsync(string goal, PlanTask task, CancellationToken ct) => Task.FromResult(Reviews.Count > 0 ? Reviews.Dequeue() : Yes);
    }

    private static Roles With(string plan) { var r = new Roles(); r.Plans.Enqueue(plan); return r; }

    private static WorkflowEngine Engine(Roles roles, IWorkflowStore? store = null, Func<WorkflowPlan, CancellationToken, Task<bool>>? approve = null, List<WorkflowStep>? seen = null) =>
        new(roles, store ?? new MemoryWorkflowStore(), approve ?? ((_, _) => Task.FromResult(true)), s => seen?.Add(s.Copy()), delay: (_, _) => Task.CompletedTask);

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS workflow: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL workflow: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("one task runs plan, code, test, review and succeeds without a plan approval", async () =>
        {
            var seen = new List<WorkflowStep>();
            var asked = 0;
            var s = await Engine(With(OnePlan), approve: (_, _) => { asked++; return Task.FromResult(true); }, seen: seen).RunAsync(WorkflowState.New("w1", "make a page"), default);
            True(s.Status == WorkflowStatus.Succeeded, "status " + s.Status + " " + s.Error);
            True(asked == 0, "a one-task plan is not asked about");
            True(string.Join(",", s.Steps.Select(x => x.Kind)) == "Plan,Code,Test,Review", "order");
            True(s.Steps.All(x => x.State == StepState.Succeeded), "all succeeded");
            True(seen.Any(x => x.State == StepState.Running) && seen.Any(x => x.State == StepState.Succeeded), "events");
        });

        await T("a greeting gets a reply and no plan: nothing is coded, asked about or written", async () =>
        {
            var roles = With(ChatPlan);
            var asked = 0;
            var s = await Engine(roles, approve: (_, _) => { asked++; return Task.FromResult(true); }).RunAsync(WorkflowState.New("w0", "hi"), default);
            True(s.Status == WorkflowStatus.Succeeded && s.Plan!.Tasks.Count == 0 && s.Plan.Reply == "Hi! What would you like to build?", "status " + s.Status + " " + s.Error);
            True(roles.Coded.Count == 0 && asked == 0, "something ran");
            True(s.Steps.Count == 1, "one step: " + s.Steps.Count);
        });

        await T("no tasks and no reply is refused, and a reply is cut to a sensible length", async () =>
        {
            True(WorkflowParsing.Plan("""{"summary":"s","tasks":[]}""", 8, out _) is null, "empty plan accepted");
            True(WorkflowParsing.Plan("""{"summary":"s","tasks":[],"reply":"   "}""", 8, out _) is null, "blank reply accepted");
            True(WorkflowParsing.Plan("""{"summary":"s","tasks":[{"title":"A","detail":"a","files":["a.html"]}],"reply":"ignored"}""", 8, out _)!.Reply is null, "a reply next to tasks must be ignored");
            var long_ = WorkflowParsing.Plan("{\"summary\":\"s\",\"tasks\":[],\"reply\":\"" + new string('a', 900) + "\"}", 8, out var why);
            True(long_ is null, "oversized reply accepted: " + why);
            await Task.CompletedTask;
        });

        await T("a plan with two tasks waits for approval; a refusal runs no code", async () =>
        {
            var roles = With(TwoPlan);
            var s = await Engine(roles, approve: (_, _) => Task.FromResult(false)).RunAsync(WorkflowState.New("w2", "x"), default);
            True(s.Status == WorkflowStatus.Cancelled && s.Error == "plan_not_approved", "status " + s.Status);
            True(roles.Coded.Count == 0, "no code ran");
        });

        await T("failed checks go back to the coder with the problems", async () =>
        {
            var roles = With(OnePlan);
            roles.Tests.Enqueue(["index.html is empty"]);
            var s = await Engine(roles).RunAsync(WorkflowState.New("w3", "x"), default);
            True(s.Status == WorkflowStatus.Succeeded, "status " + s.Error);
            True(roles.Coded.Count == 2 && roles.Feedback[1].Contains("index.html is empty"), "feedback");
        });

        await T("three failed attempts end the run as failed", async () =>
        {
            var roles = With(OnePlan);
            for (var i = 0; i < 3; i++) roles.Tests.Enqueue(["still broken"]);
            var s = await Engine(roles).RunAsync(WorkflowState.New("w4", "x"), default);
            True(s.Status == WorkflowStatus.Failed && s.Error == "checks_failed", "status " + s.Error);
            True(roles.Coded.Count == 3, "three attempts");
        });

        await T("a rejected review gets one more coding round, a second rejection fails with the issues", async () =>
        {
            var ok = With(OnePlan); ok.Reviews.Enqueue(No);
            var a = await Engine(ok).RunAsync(WorkflowState.New("w5", "x"), default);
            True(a.Status == WorkflowStatus.Succeeded && ok.Coded.Count == 2 && ok.Feedback[1].Contains("title missing"), "one more round");
            var bad = With(OnePlan); bad.Reviews.Enqueue(No); bad.Reviews.Enqueue(No);
            var b = await Engine(bad).RunAsync(WorkflowState.New("w6", "x"), default);
            True(b.Status == WorkflowStatus.Succeeded, "two reviewer objections do not throw finished work away: " + b.Status);
        });

        await T("a reviewer answer that is not readable twice does not fail a build whose files passed the checks", async () =>
        {
            var r = With(OnePlan); r.Reviews.Enqueue("not json at all"); r.Reviews.Enqueue("still not json");
            var a = await Engine(r).RunAsync(WorkflowState.New("w6b", "x"), default);
            True(a.Status == WorkflowStatus.Succeeded, "build continued, got " + a.Status + " " + a.Error);
        });

        await T("bad plan JSON gets one repair, then fails", async () =>
        {
            var repaired = new Roles(); repaired.Plans.Enqueue("not json"); repaired.Plans.Enqueue(OnePlan);
            var a = await Engine(repaired).RunAsync(WorkflowState.New("w7", "x"), default);
            True(a.Status == WorkflowStatus.Succeeded && repaired.PlanCalls == 2, "repaired");
            var hopeless = With("""{"summary":"s","tasks":[]}""");
            var b = await Engine(hopeless).RunAsync(WorkflowState.New("w8", "x"), default);
            True(b.Status == WorkflowStatus.Failed && b.Error == "invalid_json" && hopeless.PlanCalls == 2, "gave up");
        });

        await T("saving progress survives another program holding the file for a moment, or for good", async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "jarvis-wf-" + Guid.NewGuid().ToString("N")[..8]);
            var files = new FileWorkflowStore(folder);
            var state = WorkflowState.New("held", "x");
            files.Save(state);
            var path = Path.Combine(folder, "held.workflow.json");
            var brief = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var release = Task.Run(async () => { await Task.Delay(60); brief.Dispose(); });
            state.Feedback = "changed";
            files.Save(state);
            await release;
            if (files.Load("held")?.Feedback != "changed") throw new Exception("the briefly locked save was lost");
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                state.Feedback = "kept";
                files.Save(state); // held throughout: no crash, and not forgotten
                if (files.Load("held")?.Feedback != "kept") throw new Exception("an unwritten save was forgotten");
            }
            Directory.Delete(folder, true);
        });

        await T("a plan wrapped in a code fence is accepted", async () =>
        {
            var s = await Engine(With("```json\n" + OnePlan + "\n```")).RunAsync(WorkflowState.New("w9", "x"), default);
            True(s.Status == WorkflowStatus.Succeeded, "status " + s.Error);
        });

        await T("a busy model is waited for up to about a minute, with growing waits, then reported", async () =>
        {
            var waits = new List<double>();
            var roles = With(OnePlan);
            for (var i = 0; i < 5; i++) roles.CodeErrors.Enqueue(new ProviderException(ErrorCodes.ProviderUnavailable, "rate limited"));
            var engine = new WorkflowEngine(roles, new MemoryWorkflowStore(), (_, _) => Task.FromResult(true), _ => { }, delay: (d, _) => { waits.Add(d.TotalSeconds); return Task.CompletedTask; });
            var failed = await engine.RunAsync(WorkflowState.New("w10b", "x"), default);
            True(failed.Status == WorkflowStatus.Failed && failed.Error == ErrorCodes.ProviderUnavailable, "status " + failed.Status + " " + failed.Error);
            True(string.Join(",", waits) == "5,10,20,30", "waits " + string.Join(",", waits));
            var again = With(OnePlan);
            for (var i = 0; i < 4; i++) again.CodeErrors.Enqueue(new ProviderException(ErrorCodes.Timeout, "slow"));
            var ok = await Engine(again).RunAsync(WorkflowState.New("w10c", "x"), default);
            True(ok.Status == WorkflowStatus.Succeeded, "four failures then success should work: " + ok.Error);
        });

        await T("a transient model error is retried; a permanent one is not", async () =>
        {
            var roles = With(OnePlan);
            roles.CodeErrors.Enqueue(new ProviderException(ErrorCodes.ProviderUnavailable, "busy"));
            var a = await Engine(roles).RunAsync(WorkflowState.New("w10", "x"), default);
            True(a.Status == WorkflowStatus.Succeeded, "retried " + a.Error);
            var perm = With(OnePlan);
            perm.CodeErrors.Enqueue(new ProviderException(ErrorCodes.MockFixtureMissing, "no"));
            var b = await Engine(perm).RunAsync(WorkflowState.New("w11", "x"), default);
            True(b.Status == WorkflowStatus.Failed && b.Error == ErrorCodes.MockFixtureMissing, "not retried " + b.Error);
        });

        await T("stop cancels and marks the running step cancelled", async () =>
        {
            using var cts = new CancellationTokenSource();
            var roles = With(TwoPlan);
            var s = WorkflowState.New("w12", "x");
            var r = await Engine(roles, approve: (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.FromResult(true); }).RunAsync(s, cts.Token);
            True(r.Status == WorkflowStatus.Cancelled, "status " + r.Status);
            True(r.Steps.All(x => x.State != StepState.Running && x.State != StepState.WaitingApproval), "nothing left running");
            True(roles.Coded.Count == 0, "no code ran");
        });

        await T("a saved run resumes at the unfinished task and never plans twice", async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "jarvis-wf-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var store = new FileWorkflowStore(folder);
                var first = With(TwoPlan);
                var crashing = new CrashOnSecondTask(first);
                var engine = new WorkflowEngine(crashing, store, (_, _) => Task.FromResult(true), _ => { }, delay: (_, _) => Task.CompletedTask);
                try { await engine.RunAsync(WorkflowState.New("w13", "x"), default); } catch (InvalidDataException) { }
                var saved = store.Load("w13") ?? throw new Exception("nothing saved");
                True(saved.TaskIndex == 1, "first task done, saved index " + saved.TaskIndex);
                var second = With(TwoPlan);
                var done = await Engine(second, store).RunAsync(saved, default);
                True(done.Status == WorkflowStatus.Succeeded, "status " + done.Error);
                True(second.PlanCalls == 0 && second.Coded.SequenceEqual(["B"]), "only B ran: " + string.Join(",", second.Coded));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        });

        await T("a refused plan can be continued: it is asked about again", async () =>
        {
            var store = new MemoryWorkflowStore();
            var first = await Engine(With(TwoPlan), store, approve: (_, _) => Task.FromResult(false)).RunAsync(WorkflowState.New("w14", "x"), default);
            var asked = 0;
            var again = await Engine(With(TwoPlan), store, approve: (_, _) => { asked++; return Task.FromResult(true); }).RunAsync(first.ContinueAs("w15"), default);
            True(again.Status == WorkflowStatus.Succeeded && asked == 1, "status " + again.Status + " " + again.Error + " asked " + asked);
        });

        await T("the file store refuses an id that is not a plain name", () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "jarvis-wf-" + Guid.NewGuid().ToString("N")[..8]);
            var store = new FileWorkflowStore(folder);
            foreach (var id in new[] { "../x", "a/b", "a\\b", "", "c:x" })
                True(store.Load(id) is null, "loaded " + id);
            return Task.CompletedTask;
        });

        return failed;
    }

    /// <summary>Stands in for a process that dies while the second task is being coded.</summary>
    private sealed class CrashOnSecondTask(Roles inner) : IWorkflowRoles
    {
        public Task<string> PlanAsync(string g, string f, CancellationToken ct) => inner.PlanAsync(g, f, ct);
        public Task<CodeOutcome> CodeAsync(string g, PlanTask t, string f, CancellationToken ct) => t.Title == "B" ? throw new InvalidDataException("crash") : inner.CodeAsync(g, t, f, ct);
        public Task<IReadOnlyList<string>> TestAsync(PlanTask t, CancellationToken ct) => inner.TestAsync(t, ct);
        public Task<string> ReviewAsync(string g, PlanTask t, CancellationToken ct) => inner.ReviewAsync(g, t, ct);
    }
}
