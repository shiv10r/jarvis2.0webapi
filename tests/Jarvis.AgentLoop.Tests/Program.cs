using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.Providers;

// Plain console tests (xunit is not approved). Each test prints "PASS name" or "FAIL name: reason".
var failed = 0;
async Task T(string name, Func<Task> body)
{
    try { await body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.Message}"); }
}
void Eq<TV>(TV want, TV got, string what) { if (!EqualityComparer<TV>.Default.Equals(want, got)) throw new Exception($"{what}: want {want}, got {got}"); }
void True(bool v, string what) { if (!v) throw new Exception(what); }

var json = (string s) => JsonDocument.Parse(s).RootElement.Clone();

static ProviderChunk[] Say(string t) => [new(ChunkKind.TextDelta, Text: t)];
static ProviderChunk[] Call(string name) => [new(ChunkKind.ToolCalls, ToolCalls: [new ToolCall(name, JsonDocument.Parse("{}").RootElement.Clone())])];

Func<ToolCall, IAgentTool, PolicyDecision> allow = (_, _) => new(Verdict.Allow, "ok");
Func<ApprovalNeeded, CancellationToken, Task<bool>> never = (_, _) => throw new Exception("approval should not be asked");

await T("text only: RunStarted, deltas, ReplyFinal", async () =>
{
    var ev = new List<LoopEvent>();
    var loop = new AgentLoop(new Scripted(Say("Hello")), [], allow, never, ev.Add);
    var r = await loop.RunAsync("hi", default);
    True(r.Succeeded && r.FinalText == "Hello", "result");
    True(ev[0] is RunStarted && ev[^1] is ReplyFinal { Text: "Hello" }, "event order");
});

await T("allowed tool runs and its output reaches the model wrapped as data", async () =>
{
    var tool = new Tool("fs.read", "T0", _ => new(true, "FILE BODY"));
    var model = new Scripted(Call("fs.read"), Say("Done"));
    var ev = new List<LoopEvent>();
    var r = await new AgentLoop(model, [tool], allow, never, ev.Add).RunAsync("read it", default);
    Eq(1, tool.Runs, "tool runs");
    True(r.Succeeded && r.Steps == 2, "two model calls");
    True(model.Seen[1].Any(m => m.Role == "tool" && m.Content.Contains("<tool_output") && m.Content.Contains("FILE BODY")), "wrapped output sent back");
    True(ev.OfType<ToolStarted>().Any() && ev.OfType<ToolFinished>().Any(f => f.Ok), "tool events");
});

await T("policy deny: tool never runs, model is told", async () =>
{
    var tool = new Tool("fs.delete", "T2", _ => new(true, "deleted"));
    var model = new Scripted(Call("fs.delete"), Say("I could not delete it"));
    var ev = new List<LoopEvent>();
    await new AgentLoop(model, [tool], (_, _) => new(Verdict.Deny, "delete not allowed"), never, ev.Add).RunAsync("x", default);
    Eq(0, tool.Runs, "tool must not run");
    True(ev.OfType<ToolDenied>().Any(d => d.Reason == "delete not allowed"), "denied event");
    True(model.Seen[1].Any(m => m.Content.Contains("denied: delete not allowed")), "model told");
});

await T("needs approval: approved runs the tool", async () =>
{
    var tool = new Tool("shell.run", "T2", _ => new(true, "ok"));
    var asked = 0;
    var ev = new List<LoopEvent>();
    await new AgentLoop(new Scripted(Call("shell.run"), Say("ran")), [tool], (_, _) => new(Verdict.NeedsApproval, "runs code"), (a, _) => { asked++; return Task.FromResult(true); }, ev.Add).RunAsync("x", default);
    Eq(1, asked, "asked once"); Eq(1, tool.Runs, "tool runs after approval");
    True(ev.OfType<ApprovalNeeded>().Any(), "approval event");
});

await T("needs approval: rejected never runs the tool", async () =>
{
    var tool = new Tool("shell.run", "T2", _ => new(true, "ok"));
    var ev = new List<LoopEvent>();
    await new AgentLoop(new Scripted(Call("shell.run"), Say("ok")), [tool], (_, _) => new(Verdict.NeedsApproval, "runs code"), (_, _) => Task.FromResult(false), ev.Add).RunAsync("x", default);
    Eq(0, tool.Runs, "tool must not run");
    True(ev.OfType<ToolDenied>().Any(d => d.Reason == "not approved"), "denied as not approved");
});

await T("unknown tool is refused, loop continues", async () =>
{
    var ev = new List<LoopEvent>();
    var r = await new AgentLoop(new Scripted(Call("nope"), Say("fine")), [], allow, never, ev.Add).RunAsync("x", default);
    True(r.Succeeded, "finishes"); True(ev.OfType<ToolDenied>().Any(d => d.Reason == "unknown_tool"), "unknown_tool");
});

await T("tool that throws: only the exception type reaches the model", async () =>
{
    var tool = new Tool("boom", "T0", _ => throw new InvalidOperationException("C:\\secret\\path and a key"));
    var model = new Scripted(Call("boom"), Say("sorry"));
    var r = await new AgentLoop(model, [tool], allow, never, _ => { }).RunAsync("x", default);
    True(r.Succeeded, "finishes");
    True(model.Seen[1].All(m => !m.Content.Contains("secret")), "message not leaked");
    True(model.Seen[1].Any(m => m.Content.Contains("InvalidOperationException")), "type shown");
});

await T("tool output is truncated", async () =>
{
    var tool = new Tool("big", "T0", _ => new(true, new string('x', 50_000)));
    var model = new Scripted(Call("big"), Say("ok"));
    await new AgentLoop(model, [tool], allow, never, _ => { }, new AgentLoopOptions(MaxToolOutputChars: 100)).RunAsync("x", default);
    True(model.Seen[1].Any(m => m.Role == "tool" && m.Content.Length < 400 && m.Content.Contains("[truncated]")), "truncated");
});

await T("step limit: RunFailed step_limit", async () =>
{
    var tool = new Tool("loop", "T0", _ => new(true, "again"));
    var ev = new List<LoopEvent>();
    var r = await new AgentLoop(new Scripted(Call("loop")), [tool], allow, never, ev.Add, new AgentLoopOptions(MaxSteps: 3)).RunAsync("x", default);
    True(!r.Succeeded && ev.OfType<RunFailed>().Any(f => f.Code == "step_limit"), "step_limit"); Eq(3, tool.Runs, "ran 3 times");
});

await T("provider failure becomes RunFailed with its code", async () =>
{
    var ev = new List<LoopEvent>();
    var r = await new AgentLoop(new Failing(), [], allow, never, ev.Add).RunAsync("x", default);
    True(!r.Succeeded && ev.OfType<RunFailed>().Any(f => f.Code == "provider_unavailable"), "code kept");
});

await T("cancellation propagates", async () =>
{
    using var cts = new CancellationTokenSource(); cts.Cancel();
    try { await new AgentLoop(new Scripted(Say("a")), [], allow, never, _ => { }).RunAsync("x", cts.Token); throw new Exception("no exception"); }
    catch (OperationCanceledException) { }
});

// Every class named *Tests with a public static Run() that returns Task<int> is run automatically, so parallel builders add a file and never edit this one.
foreach (var t in typeof(Jarvis.AgentLoop.Tests.ToolTests).Assembly.GetTypes().Where(t => t.Name.EndsWith("Tests")).OrderBy(t => t.Name))
    if (t.GetMethod("Run", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, Type.EmptyTypes) is { } m && m.ReturnType == typeof(Task<int>))
        failed += await (Task<int>)m.Invoke(null, null)!;

Console.WriteLine($"\n{(failed == 0 ? "all passed" : failed + " failed")}");
return failed == 0 ? 0 : 1;

sealed class Failing : ILlmProvider
{
    public string Name => "failing";
    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        throw new ProviderException(ErrorCodes.ProviderUnavailable, "down");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }
}

// A fake model: each call to StreamAsync returns the next scripted turn and records the messages it was given.
sealed class Scripted(params ProviderChunk[][] turns) : ILlmProvider
{
    public string Name => "scripted";
    public List<IReadOnlyList<ChatMessage>> Seen { get; } = [];
    private int _i;
    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        Seen.Add(r.Messages.ToList());
        foreach (var c in turns[Math.Min(_i++, turns.Length - 1)]) { ct.ThrowIfCancellationRequested(); yield return c; await Task.Yield(); }
    }
}
sealed class Tool(string name, string tier, Func<JsonElement, ToolResult> run) : IAgentTool
{
    public ToolSpec Spec { get; } = new(name, "test tool", "{}");
    public string Tier { get; } = tier;
    public int Runs;
    public Task<ToolResult> RunAsync(JsonElement a, CancellationToken ct) { Runs++; return Task.FromResult(run(a)); }
}
