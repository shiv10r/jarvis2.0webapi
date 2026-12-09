using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

internal static class ContextBudgetTests
{
    private static ChatMessage M(string role, int chars, string mark = "") => new(role, mark + new string('x', chars));
    private static ChatMessage Tool(string mark, int chars) => new("tool", $"<tool_output name=\"fs.read\">\n{mark}{new string('x', chars)}\n</tool_output>");

    private sealed class Records(params ProviderChunk[][] turns) : ILlmProvider
    {
        public List<ProviderRequest> Seen { get; } = [];
        public string Name => "records";
        private int _i;
        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Seen.Add(r with { Messages = r.Messages.ToList() });
            foreach (var c in turns[Math.Min(_i++, turns.Length - 1)]) { yield return c; await Task.Yield(); }
        }
    }

    private sealed class Big : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.read", "read", "{}");
        public string Tier => "T0";
        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct) => Task.FromResult(new ToolResult(true, new string('y', 3000)));
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS context: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL context: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("nothing is touched when everything fits", () =>
        {
            var messages = new List<ChatMessage> { M("system", 40), M("user", 40, "old"), M("assistant", 40), M("user", 40, "now") };
            True(ContextBudget.Fit(messages, 10_000).SequenceEqual(messages), "changed");
            True(ContextBudget.Estimate("abcdefgh") == 2 && ContextBudget.Estimate("") == 0, "estimate");
            return Task.CompletedTask;
        });

        await T("the oldest history goes first; the system prompt and the current request always stay", () =>
        {
            var messages = new List<ChatMessage> { M("system", 400, "SYS"), M("user", 4000, "oldest"), M("assistant", 4000, "reply1"), M("user", 400, "newer"), M("assistant", 400, "reply2"), M("user", 400, "NOW") };
            var fit = ContextBudget.Fit(messages, 700);
            var marks = string.Join(",", fit.Select(m => m.Content.TrimEnd('x')));
            True(marks == "SYS,newer,reply2,NOW", marks);
            var tiny = ContextBudget.Fit(messages, 10);
            True(tiny.Count == 2 && tiny[0].Content.StartsWith("SYS") && tiny[1].Content.StartsWith("NOW"), "tiny budget");
            return Task.CompletedTask;
        });

        await T("what is sent never starts with an assistant turn (one provider refuses that)", () =>
        {
            var messages = new List<ChatMessage> { M("system", 40, "SYS"), M("user", 2000, "old"), M("assistant", 400, "reply"), M("user", 40, "NOW") };
            var fit = ContextBudget.Fit(messages, 560); // dropping only the old user turn is enough to fit
            True(fit.Select(m => m.Role).SequenceEqual(["system", "user"]), string.Join(",", fit.Select(m => m.Role)));
            return Task.CompletedTask;
        });

        await T("then old tool results are replaced, keeping the newest two and a closed data block", () =>
        {
            var messages = new List<ChatMessage> { M("system", 40), M("user", 40, "NOW"), Tool("first", 4000), Tool("second", 4000), Tool("third", 4000) };
            var fit = ContextBudget.Fit(messages, 2100);
            True(fit.Count == 5 && fit[2].Content.Contains("dropped") && !fit[2].Content.Contains("first"), "oldest result kept: " + fit[2].Content[..40]);
            True(fit[2].Content.StartsWith("<tool_output name=\"fs.read\">") && fit[2].Content.EndsWith("</tool_output>"), "data block broken: " + fit[2].Content);
            True(fit[3].Content.Contains("second") && fit[4].Content.Contains("third"), "the newest results were dropped");
            return Task.CompletedTask;
        });

        await T("the loop sends a fitted context and passes the temperature on", async () =>
        {
            var model = new Records(
                [new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.read", JsonDocument.Parse("{}").RootElement.Clone())])],
                [new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.read", JsonDocument.Parse("{}").RootElement.Clone())])],
                [new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.read", JsonDocument.Parse("{}").RootElement.Clone())])],
                [new ProviderChunk(ChunkKind.TextDelta, Text: "done")]);
            var loop = new AgentLoop(model, [new Big()], (_, _) => new(Verdict.Allow, "ok"), (_, _) => Task.FromResult(false), _ => { },
                new AgentLoopOptions(MaxContextTokens: 2600, Temperature: 0.2));
            var result = await loop.RunAsync("read it", default);
            True(result.Succeeded, "run");
            var last = model.Seen[^1];
            True(last.Temperature == 0.2, "temperature");
            True(last.Messages.Count(m => m.Role == "tool" && m.Content.Contains("dropped")) >= 1, "nothing was trimmed");
            True(last.Messages[0].Role == "system" && last.Messages.Any(m => m.Role == "user" && m.Content == "read it"), "request lost");
        });
        return failed;
    }
}
