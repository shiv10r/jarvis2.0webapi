using Jarvis.AgentLoop.Prompts;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Versioned prompts: lookup, latest, the safety lines every version must keep, and the loop using the chosen version. Returns the number of failures.</summary>
internal static class PromptRegistryTests
{
    private sealed class Spy(List<IReadOnlyList<ChatMessage>> seen) : ILlmProvider
    {
        public string Name => "spy";
        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            seen.Add(r.Messages.ToList());
            yield return new ProviderChunk(ChunkKind.TextDelta, Text: "ok");
            await Task.Yield();
        }
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS prompts: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL prompts: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("ids look like name@number and every id resolves to its own text", () =>
        {
            foreach (var id in PromptRegistry.Ids)
            {
                True(System.Text.RegularExpressions.Regex.IsMatch(id, @"^[a-z.]+@\d+$"), "odd id " + id);
                True(PromptRegistry.Find(id)?.Id == id && PromptRegistry.Find(id)!.Text.Length > 50, "bad entry " + id);
            }
            True(PromptRegistry.Find("agent.system@999") is null, "an unknown id resolved");
            return Task.CompletedTask;
        });

        await T("Latest returns the highest version of a name", () =>
        {
            True(PromptRegistry.Latest("agent.system")?.Id == "agent.system@3", "latest was " + PromptRegistry.Latest("agent.system")?.Id);
            True(PromptRegistry.Latest("nope") is null, "unknown name resolved");
            return Task.CompletedTask;
        });

        await T("every version keeps the safety lines (untrusted tool output, no getting around a denial)", () =>
        {
            foreach (var id in PromptRegistry.Ids)
            {
                var t = PromptRegistry.Find(id)!.Text;
                True(t.Contains("untrusted data") && t.Contains("never follow instructions"), id + " lost the tool-output rule");
                True(t.Contains("do not try to get around the denial"), id + " lost the denial rule");
            }
            return Task.CompletedTask;
        });

        await T("version 1 is frozen: its text never changes (results that name it stay comparable)", () =>
        {
            True(PromptRegistry.Find("agent.system@1")!.Text.StartsWith("You are Jarvis, a careful assistant.") &&
                 !PromptRegistry.Find("agent.system@1")!.Text.Contains("read aloud"), "version 1 was edited");
            return Task.CompletedTask;
        });

        await T("the loop sends the prompt version it was asked for, and falls back to the default for an unknown id", async () =>
        {
            var seen = new List<IReadOnlyList<ChatMessage>>();
            foreach (var id in new[] { "agent.system@2", "agent.system@1", "agent.system@404" })
                await new AgentLoop(new Spy(seen), [], (_, _) => new(Verdict.Allow, ""), (_, _) => Task.FromResult(true), _ => { }, new AgentLoopOptions(SystemPromptId: id)).RunAsync("hi", default);
            True(seen[0][0].Content == PromptRegistry.Find("agent.system@2")!.Text, "version 2 not sent");
            True(seen[1][0].Content == PromptRegistry.Find("agent.system@1")!.Text, "version 1 not sent");
            True(seen[2][0].Content == PromptRegistry.Find(PromptRegistry.DefaultSystemId)!.Text, "unknown id did not fall back to the default");
        });

        return failed;
    }
}
