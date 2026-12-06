using Jarvis.AgentLoop.Tools;
using Jarvis.AgentLoop.Workflows;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>The planner must know what is already in the workspace, or it plans a second copy of a page instead of changing the first.</summary>
internal static class PlannerContextTests
{
    private sealed class Capture : ILlmProvider
    {
        public string? User;
        public string Name => "capture";
        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            User = r.Messages.Last(m => m.Role == "user").Content;
            await Task.Yield();
            yield return new ProviderChunk(ChunkKind.TextDelta, Text: "{}");
        }
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        var root = Path.Combine(Path.GetTempPath(), "jarvis-plannerctx-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "shop"));
        Directory.CreateDirectory(Path.Combine(root, "node_modules", "x"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, "index.html"), "x");
        File.WriteAllText(Path.Combine(root, "shop", "menu.html"), "x");
        File.WriteAllText(Path.Combine(root, ".env"), "SECRET=1");
        File.WriteAllText(Path.Combine(root, "node_modules", "x", "i.js"), "x");
        File.WriteAllText(Path.Combine(root, ".git", "config"), "x");
        try
        {
            var model = new Capture();
            var roles = new LlmWorkflowRoles(model, new Workspace(root), (_, _) => Task.FromResult(new CodeOutcome(true, "")));
            await roles.PlanAsync("change the heading", "", default);
            var seen = model.User ?? "";
            void T(string name, bool ok) { if (ok) Console.WriteLine($"PASS planner-context: {name}"); else { failed++; Console.WriteLine($"FAIL planner-context: {name}: {seen}"); } }
            T("it lists the files that exist, so a change goes to the right one", seen.Contains("index.html") && seen.Contains("shop/menu.html"));
            T("it never lists secrets, hidden folders or dependency folders", !seen.Contains(".env") && !seen.Contains(".git") && !seen.Contains("node_modules") && !seen.Contains("i.js"));
            T("the list is data, and the instruction to edit rather than copy is there", seen.Contains("<tool_output name=\"workspace_files\">") && seen.Contains("change that file"));
            T("the goal itself is still first", seen.StartsWith("Goal:\nchange the heading", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        return failed;
    }
}
