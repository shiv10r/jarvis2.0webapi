using System.Diagnostics;
using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Tests for code.test: fixed commands only, jailed folder, minimal environment, time limit, capped output, stop. Needs node on PATH (skipped, said so, when absent).</summary>
internal static class CodeToolTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS code: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL code: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        var json = (string s) => JsonDocument.Parse(s).RootElement.Clone();

        var temp = Path.Combine(Path.GetTempPath(), "jarvis-code-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(temp, "ws");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "x");
        var ws = new Workspace(root);
        var tool = CodeTools.Create(ws)[0];
        var hasNode = NodeExists();
        void Js(string folder, string body)
        {
            var d = Path.Combine(root, folder);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "t.test.js"), "const test = require('node:test')\n" + body);
        }

        try
        {
            await T("it needs approval (T2) under the default policy", async () =>
            {
                True(tool.Tier == "T2" && DefaultPolicy.Decide(new Jarvis.Providers.ToolCall("code.test", json("{}")), tool).Verdict == Verdict.NeedsApproval, "T2 and approval");
                await Task.CompletedTask;
            });
            await T("only the three fixed kinds are accepted; a shell string is refused", async () =>
            {
                foreach (var bad in new[] { "{}", """{"kind":"rm -rf /"}""", """{"kind":"node_test; whoami"}""", """{"kind":5}""", """{"kind":"cmd"}""" })
                {
                    var r = await tool.RunAsync(json(bad), default);
                    True(!r.Ok && r.Output == "kind_invalid", $"refused {bad}: {r.Output}");
                }
            });
            await T("the folder must stay inside the workspace and be a folder", async () =>
            {
                foreach (var bad in new[] { "../outside", "/etc", "C:/Windows", ".git", ".env" })
                {
                    var r = await tool.RunAsync(json($$"""{"kind":"node_test","path":"{{bad}}"}"""), default);
                    True(!r.Ok && r.Output.StartsWith("path_"), $"refused {bad}: {r.Output}");
                }
                var file = await tool.RunAsync(json("""{"kind":"node_test","path":"a.txt"}"""), default);
                True(!file.Ok && file.Output == "not_a_directory", "a file is not a folder: " + file.Output);
            });

            if (!hasNode) { Console.WriteLine("SKIP code: node is not on PATH, the run tests did not execute"); return failed; }

            await T("a passing test run reports exit 0", async () =>
            {
                Js("pass", "test('ok', () => {})");
                var r = await tool.RunAsync(json("""{"kind":"node_test","path":"pass"}"""), default);
                True(r.Ok && r.Output.StartsWith("exit 0"), r.Output);
            });
            await T("a failing test run is not ok and says why", async () =>
            {
                Js("fail", "test('bad', () => { throw new Error('BOOM-REASON') })");
                var r = await tool.RunAsync(json("""{"kind":"node_test","path":"fail"}"""), default);
                True(!r.Ok && r.Output.StartsWith("exit 1") && r.Output.Contains("BOOM-REASON"), r.Output);
            });
            await T("secrets in the owner's environment never reach the test process", async () =>
            {
                Environment.SetEnvironmentVariable("GROQ_API_KEY", "gsk_secret_value");
                Environment.SetEnvironmentVariable("JARVIS_OWNER_TOKEN", "owner_secret_value");
                try
                {
                    Js("env", "test('no secrets', () => { if (process.env.GROQ_API_KEY || process.env.JARVIS_OWNER_TOKEN) throw new Error('LEAK') })");
                    var r = await tool.RunAsync(json("""{"kind":"node_test","path":"env"}"""), default);
                    True(r.Ok && !r.Output.Contains("LEAK") && !r.Output.Contains("secret_value"), r.Output);
                }
                finally { Environment.SetEnvironmentVariable("GROQ_API_KEY", null); Environment.SetEnvironmentVariable("JARVIS_OWNER_TOKEN", null); }
            });
            await T("a run that never ends is killed at the time limit", async () =>
            {
                Js("hang", "test('hang', () => new Promise(() => setInterval(() => {}, 1000)))");
                var quick = CodeTools.Create(ws, TimeSpan.FromSeconds(2))[0];
                var sw = Stopwatch.StartNew();
                var r = await quick.RunAsync(json("""{"kind":"node_test","path":"hang"}"""), default);
                True(!r.Ok && r.Output.StartsWith("timed_out"), r.Output);
                True(sw.Elapsed < TimeSpan.FromSeconds(20), $"returned in {sw.Elapsed.TotalSeconds:0}s");
            });
            await T("huge output is cut to the last few thousand characters", async () =>
            {
                Js("noisy", "test('noisy', () => { process.stdout.write('A'.repeat(300000) + 'THE-END') })");
                var r = await tool.RunAsync(json("""{"kind":"node_test","path":"noisy"}"""), default);
                True(r.Output.Length < CodeTools.MaxOutputChars + 200, $"length {r.Output.Length}");
                True(r.Output.Contains("THE-END"), "the end of the output is kept");
            });
            await T("stopping the run kills the test process and ends as cancelled", async () =>
            {
                Js("stop", "test('hang', () => new Promise(() => setInterval(() => {}, 1000)))");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var threw = false;
                try { await tool.RunAsync(json("""{"kind":"node_test","path":"stop"}"""), cts.Token); }
                catch (OperationCanceledException) { threw = true; }
                True(threw, "cancellation propagates");
            });
        }
        finally { try { Directory.Delete(temp, true); } catch { /* temp folder left behind is harmless */ } }
        return failed;
    }

    private static bool NodeExists()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("node", "--version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
            p!.WaitForExit(10_000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
