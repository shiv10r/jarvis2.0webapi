using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Money held for running children is gone as far as later spawns and spending checks are concerned.</summary>
static class ReservationTests
{
    static PolicyRequest With(PolicyRequest r, double used, double? reserved, double limit = 0.5)
        => r with { Budget = new BudgetInfo(used, limit, 1, 20, reserved) };

    static PolicyRequest Spawn(double budget, double used, double reserved, double limit = 0.5)
        => With(Make("agent.spawn", Json(new { role = "coder", task = "t", tools = new[] { "fs.read" }, budgetUsd = budget })), used, reserved, limit);

    public static void Run()
    {
        T("reservation: a spawn may only take what is left after earlier reservations", () =>
        {
            Expect(Spawn(0.1, 0.1, 0.3), "allow", "exactly what is left");
            Expect(Spawn(0.11, 0.1, 0.3), "budget.share", "one cent over");
            Expect(Spawn(0.49, 0.01, 0), "allow", "nothing reserved");
            Expect(Spawn(0.2, 0.1, 0, 0.3), "allow", "floating point must not refuse the exact remainder");
        });
        T("reservation: spawns in a row cannot promise the same money twice", () =>
        {
            double reserved = 0;
            var outcomes = new List<string>();
            for (var i = 0; i < 4; i++)
            {
                var d = Eval(Spawn(0.2, 0.01, reserved));
                outcomes.Add(Short(d));
                if (d.Outcome == PolicyDecision.Allow) reserved += 0.2;   // what the host does under its run lock
            }
            True(string.Join(",", outcomes) == "allow,allow,budget.share,budget.share", string.Join(",", outcomes));
        });
        T("reservation: spending checks stop when used plus reserved reaches the limit", () =>
        {
            foreach (var key in new[] { "fs.read", "fs.write", "git.push" })
            {
                Expect(With(Sample(key), 0.1, 0.4), "budget.cost", key + " all reserved");
                Expect(With(Sample(key), 0.1, 0.9), "budget.cost", key + " over-reserved");
                Expect(With(Sample(key), 0.1, 0.2, 0.3), "budget.cost", key + " floating point remainder is nothing");
            }
            Expect(With(Sample("fs.read"), 0.1, 0.39), "allow", "a cent left");
            Expect(Spawn(0, 0.1, 0.4), "budget.cost", "a free child still needs a budget");
        });
        T("reservation: the cost spike pause counts reserved money", () =>
        {
            Expect(With(Sample("fs.write"), 0.1, 0.31), "tap", "82 percent committed");
            True(Eval(With(Sample("fs.write"), 0.1, 0.31)).Rule == "anomaly", "rule");
            Expect(With(Sample("fs.write"), 0.1, 0.29), "allow", "78 percent committed");
            Expect(With(Sample("fs.read"), 0.1, 0.31), "allow", "reads continue");
        });
        T("reservation: a plan cannot plan on money held for children", () =>
        {
            var plan = """{"summary":"s","steps":[{"title":"t","tool":"ask.user","tier":"T0","level":null,"needsApproval":false}],"limits":{"maxSteps":5,"budgetUsd":0.2}}""";
            Expect(With(Make("plan.create", plan), 0.01, 0.3), "allow", "fits");
            Expect(With(Make("plan.create", plan), 0.01, 0.31), "budget.cost", "reaches into the reservation");
        });
        T("reservation: the reserved amount is required and must be a sane number", () =>
        {
            Expect(With(Sample("fs.read"), 0.01, null), "schema.invalid", "missing");
            foreach (var bad in new[] { -0.1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                Expect(With(Sample("fs.read"), 0.01, bad), "schema.invalid", "reserved " + bad);
            Expect(With(Sample("fs.read"), 0.01, 0, double.PositiveInfinity), "schema.invalid", "endless limit");
            var json = Json(Sample("fs.read"));
            True(Eval(PolicyRequest.FromJson(json)!).Outcome == PolicyDecision.Allow, "round trip");
            var without = json.Replace(",\"ReservedUsd\":0", "");
            True(without != json && Eval(PolicyRequest.FromJson(without)!).Rule == "schema.invalid", "JSON without the field");
        });
    }
}
