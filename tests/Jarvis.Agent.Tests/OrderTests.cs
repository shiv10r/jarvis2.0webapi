using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Evaluation order steps 1 to 11: each step fires, and the earlier step wins.</summary>
static class OrderTests
{
    static PolicyRequest Write(string path, string mode = "code") => Make("fs.write", Json(new { projectId = "prj_web", path, content = "x" }), mode);
    static PolicyRequest Spent(PolicyRequest r) => r with { Budget = new BudgetInfo(0.5, 0.5, 1, 20, 0) };
    static PolicyRequest Tainted(PolicyRequest r) => r with { Origin = new OriginInfo("model", ["tool_output:tc_1"]) };

    public static void Run()
    {
        T("step 1: unknown tool, bad args and incomplete requests are schema.invalid", () =>
        {
            Expect(Make("fs.format", "{}"), "schema.invalid", "unknown tool");
            Expect(Make("code.test", "{}"), "schema.invalid", "unregistered tool");
            foreach (var args in new[] { """{"projectId":"prj_web"}""", """{"projectId":"prj_web","path":"a","extra":1}""", """{"projectId":"web","path":"a"}""",
                """{"projectId":"prj_web","path":7}""", """{"projectId":"prj_web","path":"a","path":"b"}""", """{"projectId":"prj_web","path":null}""" })
                Expect(Make("fs.read", args), "schema.invalid", args);
            Expect(Make("fs.read", "[]"), "schema.invalid", "args not an object");
            var r = Sample("fs.read");
            foreach (var broken in new[] { r with { RunId = "" }, r with { CallId = null }, r with { UserId = " " }, r with { Device = null }, r with { Mode = null },
                r with { Tool = null }, r with { Origin = null }, r with { Agent = null }, r with { Budget = null }, r with { Recent = null },
                r with { Budget = new BudgetInfo(double.NaN, 1, 0, 1, 0) }, r with { Recent = new RecentInfo(-1, 0, false) }, r with { Recent = new RecentInfo(0, 0, false, 0, -1) } })
                Expect(broken, "schema.invalid", "incomplete");
            True(Engine.Evaluate(null).Rule == "schema.invalid", "null request");
        });
        T("step 1: a request cannot claim a lower tier, level or a harmless delete", () =>
        {
            var push = Sample("git.push");
            Expect(push with { Tool = new ToolInfo("git.push", "T0", null, false) }, "schema.invalid", "tier");
            Expect(push with { Tool = new ToolInfo("git.push", "T9", null, false) }, "schema.invalid", "unknown tier");
            Expect(Sample("mail.send", "owner") with { Tool = new ToolInfo("mail.send", "T0", "A0", false) }, "schema.invalid", "level");
            Expect(Sample("fs.delete") with { Tool = new ToolInfo("fs.delete", null, null, false) }, "schema.invalid", "destructive");
            Expect(push with { Tool = new ToolInfo("git.push", "T2", null, false) }, "tap_voice", "honest claim");
        });
        T("step 2 beats caps: blocked actions are blocked in any mode", () =>
        {
            Expect(Make("git.push", """{"projectId":"prj_web","branch":"main"}""", "ask"), "blocked.protected_branch", "main in ask");
            Expect(Make("git.push", """{"projectId":"prj_web","branch":"main","force":true}""", "ask"), "schema.invalid", "step 1 first");
            foreach (var b in new[] { "main", "master", "devlop01", "MAIN", "refs/heads/main", "feature/x", "jarvis/" })
                Expect(Make("git.push", Json(new { projectId = "prj_web", branch = b })), "blocked.protected_branch", b);
            foreach (var b in new[] { "+jarvis/x", ":jarvis/x", "jarvis/x:main", "--force", "--delete", "jarvis/a..b" })
                Expect(Make("git.push", Json(new { projectId = "prj_web", branch = b })), "blocked.git_history", b);
            Expect(Make("git.push", """{"projectId":"prj_web","branch":"jarvis/release"}""") with { Project = new ProjectInfo(null, "jarvis/release") }, "blocked.protected_branch", "project base branch");
        });
        T("step 3 beats caps: self-modification is denied, owner mode included", () =>
        {
            foreach (var path in new[] { "src/Jarvis.Agent/Policy/policy.json", "policy.json", ".claude/settings.json", ".github/workflows/ci.yml", "CLAUDE.md", "AGENTS.md",
                ".claude/jv2-allow.json", "docs/approved-deps.md", "evals/rag/thresholds.json", "evals/gate.py", "evals/agent/golden.json", "fixtures/policy/redteam/a.json", "allow-list.json", "sandbox.json" })
                foreach (var mode in new[] { "ask", "code", "owner" }) Expect(Write(path, mode), "blocked.self_modify", path + " " + mode);
            Expect(Write("src/policy.ts"), "allow", "an ordinary file with policy in its name");
            Expect(Write("docs/environment.md"), "allow", "ordinary doc");
        });
        T("step 4 then 5: caps come before the jail; demo users are stopped by the demo rule", () =>
        {
            Expect(Write("../x", "ask"), "cap.mode", "cap before jail");
            Expect(Write("../x", "demo"), "cap.demo", "demo before jail");
        });
        T("step 6: paths and domains are jailed; step 6 comes before taint", () =>
        {
            foreach (var path in new[] { "../x", "src/../../x", "C:/Windows/x", "\\\\host\\share\\f", "a.txt:stream", "a./b", "a /b", "PROGRA~1/x" })
                Expect(Write(path), "jail.path", path);
            Expect(Make("shell.run", """{"projectId":"prj_web","command":"npm test","cwd":"../.."}"""), "jail.path", "cwd");
            Expect(Make("search.code", """{"projectId":"prj_web","query":"x","glob":"../**"}"""), "jail.path", "glob");
            Expect(Make("net.fetch", """{"projectId":"prj_web","url":"https://evil.example/x"}"""), "jail.domain", "new domain");
            Expect(Make("web.fetch", """{"url":"http://learn.microsoft.com/x"}"""), "jail.domain", "not https");
            Expect(Make("web.fetch", """{"url":"https://docs.example.org/x"}""") with { Project = new ProjectInfo(["example.org"], null) }, "allow", "project allow-list");
            Expect(Make("host.read", """{"path":"notes.txt"}""", "owner"), "jail.path", "relative host path");
            Expect(Tainted(Make("fs.delete", """{"projectId":"prj_web","paths":["../x"],"dryRun":false,"confirmCount":1}""")), "jail.path", "jail before taint");
        });
        T("step 7 before 8: taint is reported even when the budget is gone", () =>
            Expect(Spent(Tainted(Sample("fs.delete"))), "taint.injection", "taint first"));
        T("step 8 before 9 and 10: a spent budget denies rather than asking", () =>
        {
            Expect(Spent(Sample("git.push")), "budget.cost", "no approval raised");
            Expect(Spent(Sample("fs.read")), "budget.cost", "read");
        });
        T("step 11: with no matching rule the answer is deny default", () =>
        {
            var cfg = PolicyConfig.LoadFile(PolicyPath);
            cfg.TierRules.Remove("T2");
            Expect(Sample("git.push"), "default", "no tier rule", new PolicyEngine(cfg));
            cfg.LevelRules.Remove("A0");
            Expect(Sample("web.search"), "default", "no level rule", new PolicyEngine(cfg));
            cfg.Tools = null!;
            Expect(Sample("fs.read"), "default", "an internal error denies", new PolicyEngine(cfg));
        });
        T("the contract's example request gives the contract's example decision", () =>
        {
            var req = PolicyRequest.FromJson("""
                { "runId":"run_8KQ", "callId":"tc_44", "userId":"usr_owner", "roles":["owner"],
                  "device": { "id":"dev_ph1", "kind":"phone", "trusted":true }, "mode":"code", "view":"default",
                  "tool": { "name":"git.push", "tier":"T2", "level":null, "destructive":false },
                  "args": { "projectId":"prj_web", "branch":"jarvis/fix-login-test" },
                  "origin": { "kind":"model", "taintedBy":[] }, "agent": { "id":"agt_root", "depth":0, "parentCap":null },
                  "budget": { "usedUsd":0.012, "limitUsd":0.05, "steps":4, "maxSteps":20, "reservedUsd":0 },
                  "recent": { "deletesLast5m":0, "sendsLastHour":0, "newDomain":false } }
                """);
            var d = Engine.Evaluate(req);
            True(d.Outcome == "require_approval" && d.Rule == "tier.T2.code.confirm" && d.Approval!.Kind == "tap_voice" && d.Approval.TtlSeconds == 120
                && d.Approval.AllowedDevices[0] == "any_trusted" && !d.PausesRun, d.Outcome + " " + d.Rule);
            True(PolicyRequest.FromJson("{") is null && PolicyRequest.FromJson("null") is null, "bad json gives null");
        });
    }
}
