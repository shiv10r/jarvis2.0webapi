using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Taint, budgets, rates and the anomaly pause.</summary>
static class LimitTests
{
    static PolicyRequest From(PolicyRequest r, string kind, bool intent, params string[] by) => r with { Origin = new OriginInfo(kind, by, intent) };
    static PolicyRequest Recent(PolicyRequest r, int deletes = 0, int sends = 0, bool newDomain = false, int grants = 0)
        => r with { Recent = new RecentInfo(deletes, sends, newDomain, grants) };
    static PolicyRequest Used(PolicyRequest r, double used, int steps = 1) => r with { Budget = new BudgetInfo(used, 0.5, steps, 20, 0) };

    public static void Run()
    {
        T("taint: destructive, A2 and host calls suggested by read text are ignored", () =>
        {
            foreach (var (key, mode) in new[] { ("fs.delete", "code"), ("mail.send", "owner"), ("calendar.add", "owner"), ("browser.act+submit", "owner"), ("host.exec", "owner") })
            {
                var r = Sample(key, mode);
                foreach (var source in new[] { "tool_output:tc_41", "doc:readme.md", "web:example.com" })
                    Expect(From(r, "model", false, source), "taint.injection", key + " " + source);
                foreach (var kind in new[] { "tool_output", "doc", "web", "", "system" })
                    Expect(From(r, kind, true), "taint.injection", key + " requested by " + kind);
                True(Eval(From(r, "model", true, "tool_output:tc_41")).Outcome == "require_approval", key + " the user asked for it");
                True(Eval(From(r, "user", false)).Outcome == "require_approval", key + " clean user request");
            }
        });
        T("taint: reads and ordinary writes still work after reading outside text", () =>
        {
            foreach (var key in new[] { "fs.read", "fs.write", "web.fetch", "mail.draft" })
                Expect(From(Sample(key), "model", false, "web:example.com"), "allow", key);
            Expect(From(Sample("git.push"), "model", false, "web:example.com"), "tap_voice", "T2 still asks the user");
        });
        T("budgets: cost, steps and depth", () =>
        {
            Expect(Used(Sample("fs.read"), 0.5), "budget.cost", "cost reached");
            Expect(Sample("fs.read") with { Budget = new BudgetInfo(0, 0, 1, 20, 0) }, "budget.cost", "no budget");
            Expect(Used(Sample("fs.read"), 0.01, 20), "budget.steps", "steps reached");
            Expect(Used(Sample("fs.read"), 0.01, 19), "allow", "last step");
            Expect(Sample("fs.read") with { Agent = new AgentInfo("a", 3, new CapInfo("T2", "A1")) }, "budget.depth", "too deep");
        });
        T("rates: one destructive grant per five minutes, one live grant, ten sends an hour", () =>
        {
            Expect(Recent(Sample("fs.delete"), deletes: 1), "rate.destructive", "second delete");
            Expect(Recent(Sample("fs.write"), deletes: 1), "allow", "writes are not deletes");
            foreach (var (key, mode) in new[] { ("git.push", "code"), ("fs.delete", "code"), ("mail.send", "owner"), ("host.exec", "owner") })
                Expect(Recent(Sample(key, mode), grants: 1), "rate.live_grant", key);
            Expect(Recent(Sample("fs.read"), grants: 1), "allow", "no grant needed");
            Expect(Recent(Sample("mail.send", "owner"), sends: 10), "rate.sends", "11th send");
            Expect(Recent(Sample("calendar.add", "owner"), sends: 12), "rate.sends", "calendar counts");
            Expect(Recent(Sample("mail.draft"), sends: 10), "allow", "a draft sends nothing");
        });
        void Anomaly(PolicyRequest r, string what)
        {
            var d = Eval(r);
            True(d.Outcome == "require_approval" && d.Approval!.Kind == "tap" && d.Rule == "anomaly" && d.PausesRun, $"{what}: {d.Outcome} {d.Rule}");
        }
        T("anomaly: new domain, many sends, many deletes or a cost spike pause the run for a tap", () =>
        {
            Anomaly(Recent(Sample("web.fetch"), newDomain: true), "new domain");
            Anomaly(Recent(Sample("net.fetch"), newDomain: true), "new domain over a voice approval");
            Anomaly(Recent(Sample("mail.send", "owner"), sends: 5), "many sends");
            Anomaly(Recent(Sample("fs.write"), deletes: 3), "many deletes");
            Anomaly(Used(Sample("fs.write"), 0.4), "cost spike on a write");
            Anomaly(Used(Sample("git.push"), 0.45), "cost spike over a voice approval");
            Expect(Used(Sample("fs.read"), 0.45), "allow", "reads continue");
            Expect(Used(Sample("fs.write"), 0.39), "allow", "below the spike");
            Expect(Recent(Sample("fs.write"), newDomain: true), "allow", "no url involved");
        });
        T("anomaly never weakens a stronger approval and never turns a deny into a question", () =>
        {
            var d = Eval(Used(Sample("host.exec", "owner"), 0.45));
            True(d.Approval!.Kind == "pin" && d.PausesRun, "pin stays pin: " + d.Rule);
            Expect(Used(Make("fs.delete", """{"projectId":"prj_web","paths":["dist"],"dryRun":false,"confirmCount":42}"""), 0.45), "tap_count", "bulk delete stays bulk");
            Expect(Used(Sample("git.push", "ask"), 0.45), "cap.mode", "deny stays deny");
        });
        T("anomaly does not open a second approval while one is live", () =>
            Expect(Used(Recent(Sample("fs.write"), grants: 1), 0.45), "rate.live_grant", "second card"));
    }
}
