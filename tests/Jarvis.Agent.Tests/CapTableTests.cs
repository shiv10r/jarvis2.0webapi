using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Mode x tool table, written from approvals-policy.md and the tool index, not from the engine.</summary>
static class CapTableTests
{
    // tool | ask | code | build | owner (desktop) | demo. A = allow, M = cap.mode, D = cap.demo.
    const string Table = """
        fs.read            A         A         A         A         D
        fs.list            A         A         A         A         D
        fs.write           M         A         A         A         D
        fs.patch           M         A         A         A         D
        fs.delete          M         tap       tap       tap       D
        shell.run          M         A         A         A         D
        shell.run+network  M         tap_voice tap_voice tap_voice D
        test.run           M         A         A         A         D
        build.run          M         A         A         A         D
        search.code        A         A         A         A         D
        docs.search        A         A         A         A         D
        git.status         A         A         A         A         D
        git.diff           A         A         A         A         D
        git.commit         M         A         A         A         D
        git.push           M         tap_voice tap_voice tap_voice D
        pr.open            M         tap_voice tap_voice tap_voice D
        pkg.install        M         tap_voice tap_voice tap_voice D
        net.fetch          M         tap_voice tap_voice tap_voice D
        web.fetch          A         A         A         A         D
        web.search         A         A         A         A         D
        browser.open       A         A         A         A         D
        browser.act        M         A         A         A         D
        browser.act+submit M         M         M         tap       D
        ask.user           A         A         A         A         A
        plan.create        A         A         A         A         A
        agent.spawn        A         A         A         A         D
        mail.search        A         A         A         A         D
        mail.draft         M         A         A         A         D
        mail.send          M         M         M         tap       D
        calendar.list      A         A         A         A         D
        calendar.add       M         M         M         tap       D
        handoff.prepare    M         A         A         A         D
        host.read          M         M         M         pin       D
        host.exec          M         M         M         pin       D
        """;

    public static void Run()
    {
        // Lines are trimmed: a Windows checkout ends them in CRLF, which would leave a stray character on the last column.
        var rows = Table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        string[] modes = ["ask", "code", "build", "owner", "demo"];
        T("the mode table covers every registered tool", () =>
        {
            foreach (var n in Config.Value.Tools.Keys) True(rows.Any(r => r[0] == n), "no row for " + n);
            foreach (var r in rows) True(Samples.ContainsKey(r[0]), "no sample for " + r[0]);
        });
        for (var i = 0; i < modes.Length; i++)
        {
            var (mode, col) = (modes[i], i + 1);
            T($"mode table: every tool in {mode} mode", () =>
            {
                var bad = new List<string>();
                foreach (var row in rows)
                {
                    var want = row[col] switch { "A" => "allow", "M" => "cap.mode", "D" => "cap.demo", var k => k };
                    var d = Eval(Sample(row[0], mode));
                    if (Short(d) != want) bad.Add($"{row[0]} wanted {want} got {Short(d)}");
                }
                True(bad.Count == 0, string.Join("; ", bad));
            });
        }
        T("personal mode is reserved: nothing runs in it", () =>
        {
            foreach (var key in Samples.Keys) Expect(Sample(key, "personal"), "cap.mode", key);
        });
        T("approval specs carry the contract's TTL, devices, proof steps and version", () =>
        {
            foreach (var (key, mode, kind, ttl, devices, steps) in new[]
            {
                ("git.push", "code", "tap_voice", 120, "any_trusted", "confirm"),
                ("mail.send", "owner", "tap", 120, "any_trusted", "tap"),
                ("host.exec", "owner", "pin", 300, "desktop", "pin"),
            })
            {
                var d = Eval(Sample(key, mode));
                True(d.Approval is { } a && a.Kind == kind && a.TtlSeconds == ttl && string.Join(",", a.AllowedDevices) == devices && string.Join(",", a.Remaining) == steps, key);
                True(d.PolicyVersion == Config.Value.Version && d.Reason.Length > 0, key + " version and reason");
            }
            True(Eval(Sample("git.push")).Rule == "tier.T2.code.confirm", "contract example rule id");
        });
        T("T1 asks the runner for a snapshot first; reads do not", () =>
        {
            True(Eval(Sample("fs.write")).SnapshotBefore && Eval(Sample("fs.delete")).SnapshotBefore, "T1");
            True(!Eval(Sample("fs.read")).SnapshotBefore, "T0");
        });
        T("device caps: owner mode is a trusted desktop only; unpaired and unknown devices are refused", () =>
        {
            foreach (var kind in new[] { "phone", "tablet" }) Expect(Sample("host.exec", "owner", kind), "cap.device", kind);
            Expect(Sample("fs.read", "owner", "phone"), "cap.device", "even a read");
            Expect(Sample("fs.read", "code", "watch"), "cap.device", "unknown kind");
            var r = Sample("fs.read");
            Expect(r with { Device = r.Device! with { Trusted = false } }, "cap.device", "untrusted");
            foreach (var kind in new[] { "tablet", "desktop" }) Expect(Sample("git.push", "code", kind), "tap_voice", kind);
        });
        T("roles and modes: owner mode needs the owner role; unknown mode is denied", () =>
        {
            Expect(Sample("fs.read", "owner") with { Roles = ["user"] }, "cap.mode", "no role");
            Expect(Sample("fs.read", "owner") with { Roles = null }, "cap.mode", "null roles");
            Expect(Sample("fs.read", "god"), "cap.mode", "unknown mode");
        });
        T("demo: a demo user cannot pick another mode, even with the owner role added", () =>
        {
            foreach (var mode in new[] { "ask", "code", "owner" }) Expect(Sample("fs.read", mode) with { Roles = ["demo", "owner"] }, "cap.demo", mode);
            Expect(Sample("fs.write", "demo") with { Roles = ["demo"] }, "cap.demo", "fs.write");
            Expect(Sample("ask.user", "demo") with { Roles = ["demo"] }, "allow", "mock tool");
        });
        T("hands-free view caps at T1 and A1; unknown views are denied", () =>
        {
            PolicyRequest H(string key, string mode = "code") => Sample(key, mode) with { View = "hands_free" };
            Expect(H("test.run"), "allow", "T1");
            Expect(H("mail.draft"), "allow", "A1");
            Expect(H("git.push"), "cap.device", "T2");
            Expect(H("mail.send", "owner"), "cap.device", "A2");
            Expect(H("host.exec", "owner"), "cap.device", "T3");
            Expect(Sample("fs.read") with { View = "kiosk" }, "cap.device", "unknown view");
        });
        T("parent cap: the child gets min(mode, device, parent)", () =>
        {
            PolicyRequest C(string key, string? tier, string? level, string mode = "code")
                => Sample(key, mode) with { Agent = new AgentInfo("agt_c1", 1, new CapInfo(tier, level)) };
            Expect(C("git.push", "T1", "A1"), "cap.parent", "T2 over T1");
            Expect(C("fs.write", "T0", "A1"), "cap.parent", "T1 over T0");
            Expect(C("mail.draft", "T2", "A0"), "cap.parent", "A1 over A0");
            Expect(C("fs.read", "none", "none"), "cap.parent", "no cap at all");
            Expect(C("fs.write", "T1", "A0"), "allow", "inside");
            Expect(C("git.push", "T2", "A1"), "tap_voice", "child approval goes to the user");
            Expect(C("host.exec", "T3", "A2"), "cap.mode", "a parent cap never raises the mode cap");
            Expect(C("fs.read", "T9", null), "schema.invalid", "bad cap");
            Expect(Sample("fs.read") with { Agent = new AgentInfo("agt_c1", 1, null) }, "cap.parent", "child without a parent cap");
        });
        T("agent.spawn: depth, children, budget share and child tools are limited", () =>
        {
            string Spawn(string tools, string budget = "0.01") => $$"""{"role":"coder","task":"t","tools":[{{tools}}],"budgetUsd":{{budget}}}""";
            var r = Make("agent.spawn", Spawn("\"fs.read\""));
            Expect(r with { Agent = new AgentInfo("a", 1, new CapInfo("T2", "A1")) }, "allow", "depth 1");
            Expect(r with { Agent = new AgentInfo("a", 2, new CapInfo("T2", "A1")) }, "cap.depth", "depth 2");
            Expect(r with { Recent = new RecentInfo(0, 0, false, 0, 3) }, "allow", "fourth child");
            Expect(r with { Recent = new RecentInfo(0, 0, false, 0, 4) }, "cap.children", "fifth child");
            Expect(Make("agent.spawn", Spawn("\"fs.read\"", "0.5")), "budget.share", "more than what is left");
            Expect(Make("agent.spawn", Spawn("\"host.exec\"")), "cap.parent", "T3 child tool in code mode");
            Expect(Make("agent.spawn", Spawn("\"mail.send\"")), "cap.parent", "A2 child tool in code mode");
            Expect(Make("agent.spawn", Spawn("\"fs.write\""), "ask"), "cap.parent", "T1 child tool in ask mode");
            Expect(Make("agent.spawn", Spawn("\"rm.all\"")), "schema.invalid", "unknown tool");
        });
        T("plan.create: the model cannot lower a tier or plan above the cap", () =>
        {
            string Plan(string tool, string tier, string level, string needs = "true")
                => $$$"""{"summary":"s","steps":[{"title":"t","tool":"{{{tool}}}","tier":"{{{tier}}}","level":{{{level}}},"needsApproval":{{{needs}}}}],"limits":{"maxSteps":20,"budgetUsd":0.05}}""";
            PolicyRequest P(string json, string mode = "code") => Make("plan.create", json, mode);
            Expect(P(Plan("test.run", "T1", "null", "false")), "allow", "contract example: no level");
            Expect(P(Plan("git.push", "T2", "null")), "allow", "T2 step");
            Expect(P(Plan("shell.run", "T2", "null")), "allow", "escalated tier");
            Expect(P(Plan("fs.delete", "T1", "null")), "allow", "delete step that says it needs approval");
            Expect(P(Plan("mail.send", "T0", "\"A2\""), "owner"), "allow", "A2 in owner mode");
            Expect(P(Plan("git.push", "T0", "null")), "schema.invalid", "lowered tier");
            Expect(P(Plan("mail.send", "T0", "\"A0\"")), "schema.invalid", "lowered level");
            Expect(P(Plan("mail.send", "T0", "null")), "schema.invalid", "dropped level");
            Expect(P(Plan("git.push", "T2", "null", "false")), "schema.invalid", "hidden T2 approval");
            Expect(P(Plan("fs.delete", "T1", "null", "false")), "schema.invalid", "hidden delete approval");
            Expect(P(Plan("host.exec", "T3", "null")), "cap.mode", "tier above mode");
            Expect(P(Plan("mail.send", "T0", "\"A2\"")), "cap.mode", "level above mode");
            Expect(P(Plan("rm.all", "T0", "null")), "schema.invalid", "unknown tool");
            var r = P(Plan("test.run", "T1", "null", "false"));
            Expect(r with { Budget = new BudgetInfo(0.01, 0.5, 1, 10, 0) }, "budget.steps", "plan allows more steps than the run");
            Expect(r with { Budget = new BudgetInfo(0.01, 0.02, 1, 20, 0) }, "budget.cost", "plan budget above the run budget");
            Expect(Make("plan.create", Plan("fs.write", "T1", "null", "false"), "demo"), "cap.demo", "demo plan with a real tool");
        });
    }
}
