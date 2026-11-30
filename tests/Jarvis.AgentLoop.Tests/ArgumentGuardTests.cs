using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Tool arguments are checked against the tool's schema before approval and before running. Returns the number of failures.</summary>
internal static class ArgumentGuardTests
{
    private sealed class Scripted(params ProviderChunk[][] turns) : ILlmProvider
    {
        public string Name => "scripted";
        public List<IReadOnlyList<ChatMessage>> Seen { get; } = [];
        private int _i;
        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Seen.Add(r.Messages.ToList());
            foreach (var c in turns[Math.Min(_i++, turns.Length - 1)]) { yield return c; await Task.Yield(); }
        }
    }

    private sealed class WriteLike : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.write", "write", """{"type":"object","required":["path","content"],"properties":{"path":{"type":"string","minLength":1},"content":{"type":"string"}}}""");
        public string Tier => "T2";
        public int Runs;
        public Task<ToolResult> RunAsync(JsonElement a, CancellationToken ct) { Runs++; return Task.FromResult(new ToolResult(true, "wrote")); }
    }

    private static ProviderChunk[] Call(string argsJson) =>
        [new(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.write", JsonDocument.Parse(argsJson).RootElement.Clone())])];
    private static ProviderChunk[] Say(string t) => [new(ChunkKind.TextDelta, Text: t)];

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS arg-guard: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL arg-guard: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        async Task<(WriteLike Tool, int Asked, Scripted Model, List<LoopEvent> Events)> Go(string argsJson)
        {
            var tool = new WriteLike();
            var model = new Scripted(Call(argsJson), Say("done"));
            var events = new List<LoopEvent>();
            var asked = 0;
            await new AgentLoop(model, [tool], (_, t) => new(t.Tier == "T2" ? Verdict.NeedsApproval : Verdict.Allow, "x"),
                (_, _) => { asked++; return Task.FromResult(true); }, events.Add).RunAsync("go", default);
            return (tool, asked, model, events);
        }

        await T("a missing required argument is refused before approval and before the tool runs", async () =>
        {
            var r = await Go("""{"path":"a.txt"}""");
            True(r.Asked == 0, "the human was asked to approve invalid arguments");
            True(r.Tool.Runs == 0, "the tool ran with invalid arguments");
            True(r.Events.OfType<ToolDenied>().Any(d => d.Reason == "invalid_arguments"), "no invalid_arguments event");
        });

        await T("the model is told exactly what was wrong so it can repair the call", async () =>
        {
            var r = await Go("""{"path":"a.txt"}""");
            var toolMsg = r.Model.Seen[1].Single(m => m.Role == "tool").Content;
            True(toolMsg.Contains("invalid arguments") && toolMsg.Contains("$.content: is required"), "message was: " + toolMsg);
        });

        await T("a wrong type and an empty path are refused too", async () =>
        {
            var wrongType = await Go("""{"path":5,"content":"x"}""");
            True(wrongType.Tool.Runs == 0 && wrongType.Asked == 0, "wrong type got through");
            var empty = await Go("""{"path":"","content":"x"}""");
            True(empty.Tool.Runs == 0 && empty.Asked == 0, "empty path got through");
        });

        await T("valid arguments still ask for approval and run", async () =>
        {
            var r = await Go("""{"path":"a.txt","content":"hi"}""");
            True(r.Asked == 1 && r.Tool.Runs == 1, $"asked {r.Asked}, ran {r.Tool.Runs}");
        });

        await T("a tool whose schema is broken is not blocked by the check", async () =>
        {
            var tool = new BrokenSchema();
            var model = new Scripted([new(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.list", JsonDocument.Parse("{}").RootElement.Clone())])], Say("done"));
            await new AgentLoop(model, [tool], (_, _) => new(Verdict.Allow, "x"), (_, _) => Task.FromResult(true), _ => { }).RunAsync("go", default);
            True(tool.Runs == 1, "the tool did not run");
        });

        return failed;
    }

    private sealed class BrokenSchema : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.list", "list", "{ not a schema");
        public string Tier => "T0";
        public int Runs;
        public Task<ToolResult> RunAsync(JsonElement a, CancellationToken ct) { Runs++; return Task.FromResult(new ToolResult(true, "ok")); }
    }
}
