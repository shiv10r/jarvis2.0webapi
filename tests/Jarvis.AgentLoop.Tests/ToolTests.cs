using System.Diagnostics;
using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Tests for the read-only tools and the default policy. Returns the number of failures.</summary>
internal static class ToolTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS tools: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL tools: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var temp = Path.Combine(Path.GetTempPath(), "jarvis-tools-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(temp, "ws");
        var outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(root, "src", "a.txt"), "hello world\nsecond line with NEEDLE\n");
        File.WriteAllText(Path.Combine(root, ".env"), "KEY=supersecret");
        File.WriteAllText(Path.Combine(root, "deploy.pem"), "PRIVATE");
        File.WriteAllText(Path.Combine(outside, "stolen.txt"), "OUTSIDE");
        File.WriteAllBytes(Path.Combine(root, "bin.dat"), [1, 2, 0, 3]);

        var ws = new Workspace(root);
        var tools = ReadOnlyTools.Create(ws).ToDictionary(t => t.Spec.Name);
        async Task<ToolResult> Call(string tool, string json) => await tools[tool].RunAsync(JsonDocument.Parse(json).RootElement.Clone(), default);

        await T("fs.read reads a file inside the workspace", async () => { var r = await Call("fs.read", """{"path":"src/a.txt"}"""); True(r.Ok && r.Output.Contains("hello world"), r.Output); });
        await T("fs.read rejects traversal, absolute and drive paths", async () =>
        {
            foreach (var p in new[] { "../outside/stolen.txt", "src/../../outside/stolen.txt", "/etc/passwd", @"C:\Windows\win.ini", "C:/Windows/win.ini", @"..\outside\stolen.txt" })
            { var r = await Call("fs.read", JsonSerializer.Serialize(new { path = p })); True(!r.Ok && !r.Output.Contains("OUTSIDE"), $"{p} -> {r.Output}"); }
        });
        await T("fs.read refuses secret files and the git folder", async () =>
        {
            foreach (var p in new[] { ".env", ".env.local", "deploy.pem", ".git/config", "src/.ENV" })
            { var r = await Call("fs.read", JsonSerializer.Serialize(new { path = p })); True(!r.Ok && !r.Output.Contains("supersecret"), $"{p} -> {r.Output}"); }
        });
        await T("fs.read refuses Windows aliases (trailing dot, device names)", async () =>
        {
            foreach (var p in new[] { "src/a.txt.", "src/a.txt ", "nul", "con.txt", "src/aux" })
            { var r = await Call("fs.read", JsonSerializer.Serialize(new { path = p })); True(!r.Ok, $"{p} should be refused"); }
        });
        await T("fs.read reports binary files and missing files", async () =>
        {
            True((await Call("fs.read", """{"path":"bin.dat"}""")).Output == "binary_file", "binary");
            True((await Call("fs.read", """{"path":"nope.txt"}""")).Output == "not_found", "missing");
        });
        await T("a junction pointing outside the workspace is refused", async () =>
        {
            var link = Path.Combine(root, "escape");
            var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            p.WaitForExit();
            if (!Directory.Exists(link)) { Console.WriteLine("  (junction not created on this platform; skipped)"); return; }
            var r = await Call("fs.read", """{"path":"escape/stolen.txt"}""");
            True(!r.Ok && !r.Output.Contains("OUTSIDE"), r.Output);
            var l = await Call("fs.list", """{"path":"escape"}""");
            True(!l.Ok, "list through the junction must be refused");
        });
        await T("fs.list lists entries, hides secrets and .git", async () =>
        {
            var r = await Call("fs.list", """{"path":"."}""");
            True(r.Ok && r.Output.Contains("src/") && !r.Output.Contains(".env") && !r.Output.Contains("deploy.pem"), r.Output);
        });
        await T("fs.search finds text and never returns secret file content", async () =>
        {
            var r = await Call("fs.search", """{"query":"NEEDLE"}""");
            True(r.Ok && r.Output.Contains("src/a.txt:2:"), r.Output);
            var s = await Call("fs.search", """{"query":"supersecret"}""");
            True(s.Output == "no matches", s.Output);
        });
        await T("fs.search rejects an empty or huge query", async () =>
        {
            True(!(await Call("fs.search", """{"query":""}""")).Ok, "empty");
            True(!(await Call("fs.search", JsonSerializer.Serialize(new { query = new string('a', 500) }))).Ok, "long");
        });
        await T("default policy: T0 allowed, T1 to T3 ask, unknown tier denied", async () =>
        {
            var call = new ToolCall("x", JsonDocument.Parse("{}").RootElement.Clone());
            IAgentTool Fake(string tier) => new FakeTool(tier);
            True(DefaultPolicy.Decide(call, Fake("T0")).Verdict == Verdict.Allow, "T0");
            foreach (var t in new[] { "T1", "T2", "T3" }) True(DefaultPolicy.Decide(call, Fake(t)).Verdict == Verdict.NeedsApproval, t);
            True(DefaultPolicy.Decide(call, Fake("T9")).Verdict == Verdict.Deny, "unknown");
            await Task.CompletedTask;
        });

        try { Directory.Delete(temp, true); } catch { /* junction cleanup is best effort */ }
        return failed;
    }

    private sealed class FakeTool(string tier) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fake", "", "{}");
        public string Tier { get; } = tier;
        public Task<ToolResult> RunAsync(JsonElement a, CancellationToken ct) => Task.FromResult(new ToolResult(true, ""));
    }
}
