using System.Diagnostics;
using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>fs.write: a T2 tool that stays inside the workspace. Returns the number of failures.</summary>
internal static class WriteToolTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS write: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL write: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var temp = Path.Combine(Path.GetTempPath(), "jarvis-write-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(temp, "ws");
        var outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(root); Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(root, "keep.txt"), "old");
        var tool = WriteTools.Create(new Workspace(root)).Single();
        async Task<ToolResult> Call(object args) => await tool.RunAsync(JsonSerializer.SerializeToElement(args), default);

        await T("it is a T2 tool, so the default policy asks a human first", async () =>
        {
            True(tool.Tier == "T2", "tier");
            True(DefaultPolicy.Decide(new Jarvis.Providers.ToolCall("fs.write", JsonSerializer.SerializeToElement(new { })), tool).Verdict == Verdict.NeedsApproval, "needs approval");
            await Task.CompletedTask;
        });
        await T("creates a new file and a new folder inside the workspace", async () =>
        {
            var r = await Call(new { path = "notes/today.txt", content = "hello" });
            True(r.Ok && File.ReadAllText(Path.Combine(root, "notes", "today.txt")) == "hello", r.Output);
        });
        await T("replaces an existing file completely and leaves no temp file", async () =>
        {
            var r = await Call(new { path = "keep.txt", content = "new" });
            True(r.Ok && File.ReadAllText(Path.Combine(root, "keep.txt")) == "new", r.Output);
            True(!Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "temp file left behind");
        });
        await T("refuses traversal, absolute paths, drive paths and Windows aliases", async () =>
        {
            foreach (var p in new[] { "../outside/x.txt", "..\\outside\\x.txt", "/abs.txt", "C:/x.txt", "a/../../outside/x.txt", "nul", "a.txt.", "con.txt" })
            { var r = await Call(new { path = p, content = "x" }); True(!r.Ok, $"{p} was accepted"); }
            True(!File.Exists(Path.Combine(outside, "x.txt")), "a file was written outside the workspace");
        });
        await T("refuses secret file names, the git folder and directories", async () =>
        {
            foreach (var p in new[] { ".env", ".env.local", "deploy.pem", ".git/config", "src/.ENV", "id_rsa" })
            { var r = await Call(new { path = p, content = "x" }); True(!r.Ok, $"{p} was accepted"); }
            Directory.CreateDirectory(Path.Combine(root, "folder"));
            True(!(await Call(new { path = "folder", content = "x" })).Ok, "wrote over a directory");
        });
        await T("refuses a junction that points outside the workspace", async () =>
        {
            var link = Path.Combine(root, "escape");
            var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            p.WaitForExit();
            if (!Directory.Exists(link)) { Console.WriteLine("  (junction not created on this platform; skipped)"); return; }
            var r = await Call(new { path = "escape/pwned.txt", content = "x" });
            True(!r.Ok && !File.Exists(Path.Combine(outside, "pwned.txt")), "wrote through the junction: " + r.Output);
        });
        await T("enforces the size limit and requires content", async () =>
        {
            True((await Call(new { path = "big.txt", content = new string('x', WriteTools.MaxBytes + 1) })).Output == "too_large", "size");
            True((await Call(new { path = "big.txt", content = new string('x', WriteTools.MaxBytes) })).Ok, "exactly the limit is fine");
            True((await Call(new { path = "n.txt" })).Output == "content_required", "content required");
        });
        await T("wrong argument types do not throw", async () =>
        {
            True(!(await tool.RunAsync(JsonSerializer.SerializeToElement(new { path = 5, content = 7 }), default)).Ok, "numbers");
            True(!(await tool.RunAsync(JsonSerializer.SerializeToElement("text"), default)).Ok, "not an object");
        });

        try { Directory.Delete(temp, true); } catch { }
        return failed;
    }
}
