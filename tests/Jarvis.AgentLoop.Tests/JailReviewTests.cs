using System.Text.Json;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Security review D-044: bypasses of the workspace jail that the first tests missed. Returns the number of failures.</summary>
internal static class JailReviewTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS jail-review: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL jail-review: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var root = Path.Combine(Path.GetTempPath(), "jarvis-jailrev-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, ".ssh")); Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, ".env"), "SECRET=1");
        File.WriteAllText(Path.Combine(root, ".ssh", "config"), "HostName evil");
        File.WriteAllText(Path.Combine(root, "src", "a.txt"), "NEEDLE here");
        var ws = new Workspace(root);
        var tools = ReadOnlyTools.Create(ws).Concat(WriteTools.Create(ws)).ToDictionary(t => t.Spec.Name);
        async Task<ToolResult> Call(string tool, object args) => await tools[tool].RunAsync(JsonSerializer.SerializeToElement(args), default);

        await T("an 8.3 short name cannot reach a secret or the git folder", async () =>
        {
            foreach (var p in new[] { "ENV~1", "env~1", "GIT~1", "src/A~1.TXT", "PROGRA~1" })
            {
                var r = await Call("fs.read", new { path = p });
                True(!r.Ok && !r.Output.Contains("SECRET"), $"{p} -> {r.Output}");
                True(!(await Call("fs.write", new { path = p, content = "x" })).Ok, $"write {p} accepted");
            }
        });
        await T("every Windows device name is refused, including numbered ports and console handles", async () =>
        {
            foreach (var p in new[] { "com4", "COM9", "com0", "lpt7", "conin$", "CONOUT$", "clock$", "com¹", "lpt²", "nul.txt", "aux.log" })
                True(!(await Call("fs.read", new { path = p })).Ok, $"{p} accepted");
        });
        await T("credential folders are protected for read, list and search", async () =>
        {
            foreach (var p in new[] { ".ssh/config", ".aws/credentials", ".gnupg/key", ".kube/config", ".docker/config.json", ".config/x" })
                True(!(await Call("fs.read", new { path = p })).Ok, $"{p} readable");
            True(!(await Call("fs.write", new { path = ".ssh/authorized_keys", content = "x" })).Ok, ".ssh writable");
            var list = await Call("fs.list", new { path = "." });
            True(list.Ok && !list.Output.Contains(".ssh") && !list.Output.Contains(".env") && list.Output.Contains("src/"), list.Output);
            var search = await Call("fs.search", new { query = "evil" });
            True(search.Output == "no matches", "search read a credential folder: " + search.Output);
        });
        await T("search stops at a depth and size limit instead of walking everything", async () =>
        {
            var deep = root;
            for (var i = 0; i < 12; i++) { deep = Path.Combine(deep, "d" + i); Directory.CreateDirectory(deep); }
            File.WriteAllText(Path.Combine(deep, "far.txt"), "FARNEEDLE");
            True((await Call("fs.search", new { query = "FARNEEDLE" })).Output == "no matches", "found a file deeper than the limit");
            True((await Call("fs.search", new { query = "NEEDLE" })).Output.Contains("src/a.txt"), "normal depth still searched");
        });

        try { Directory.Delete(root, true); } catch { }
        await Task.CompletedTask;
        return failed;
    }
}
