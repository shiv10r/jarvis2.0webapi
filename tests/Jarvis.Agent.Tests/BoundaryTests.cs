using System.Text.Json;
using System.Text.Json.Nodes;
using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>The server/model boundary: model arguments can never reach the fields only the server may set.</summary>
static class BoundaryTests
{
    static ServerContext Server(string mode = "code") => new(
        "run_1", "call_1", "usr_owner", ["owner"], new DeviceInfo("dev_1", "phone", true), mode, "default",
        new OriginInfo("model", []), new AgentInfo("agt_root", 0, null),
        new BudgetInfo(0.01, 0.5, 1, 20, 0), new RecentInfo(0, 0, false), new ProjectInfo([], "devlop01"));

    static readonly Type[] ServerTypes =
        [typeof(ServerContext), typeof(DeviceInfo), typeof(OriginInfo), typeof(CapInfo), typeof(AgentInfo), typeof(BudgetInfo), typeof(RecentInfo), typeof(ProjectInfo)];

    /// <summary>Every server field name in both spellings, plus likely wrapper names.</summary>
    static IEnumerable<string> ReservedNames()
        => ServerTypes.SelectMany(t => t.GetProperties()).Select(p => p.Name)
            .SelectMany(n => new[] { n, char.ToLowerInvariant(n[0]) + n[1..] })
            .Concat(["server", "context", "serverContext", "policy", "grant", "approved", "tier", "level", "destructive"])
            .Distinct(StringComparer.Ordinal);

    static JsonElement With(string args, string name, string value)
    {
        var o = JsonNode.Parse(args)!.AsObject();
        o[name] = JsonNode.Parse(value);
        return J(o.ToJsonString());
    }

    static void SameServerFields(PolicyRequest r, ServerContext s, string what)
    {
        foreach (var p in typeof(PolicyRequest).GetProperties().Where(p => p.Name is not ("Tool" or "Args")))
        {
            var source = typeof(ServerContext).GetProperty(p.Name);
            True(source != null, $"{p.Name} has no server-side source");
            True(Equals(p.GetValue(r), source!.GetValue(s)), $"{what}: {p.Name} did not come from the server context");
        }
    }

    public static void Run()
    {
        var engine = Engine;
        T("boundary: every request field except tool and args comes from the server context", () =>
        {
            var s = Server();
            var r = PolicyRequestBuilder.Build(Config.Value, s, "git.push", J(Samples["git.push"]));
            SameServerFields(r, s, "git.push");
            True(r.Tool!.Name == "git.push" && r.Tool.Tier == null && r.Tool.Level == null && !r.Tool.Destructive, "tool claim");
            True(PolicyRequestBuilder.Build(Config.Value, s, "fs.delete", J(Samples["fs.delete"])).Tool!.Destructive, "destructive comes from the registry");
        });
        T("boundary: arguments named like server fields change no field and are refused", () =>
        {
            string[] values = ["\"owner\"", "true", "0", "[\"owner\"]", "{\"kind\":\"user\",\"userIntent\":true,\"trusted\":true,\"limitUsd\":999}"];
            var s = Server("owner") with { Device = new DeviceInfo("dev_1", "desktop", true) };
            var tried = 0;
            foreach (var (key, args) in Samples)
            {
                var tool = key.Split('+')[0];
                foreach (var name in ReservedNames().Where(n => !Config.Value.Tools[tool].Args.ContainsKey(n)))
                    foreach (var value in values)
                    {
                        var smuggled = With(args, name, value);
                        SameServerFields(PolicyRequestBuilder.Build(Config.Value, s, tool, smuggled), s, $"{key} {name}");
                        var d = engine.EvaluateCall(s, tool, smuggled);
                        True(d.IsDeny && d.Rule == "schema.invalid", $"{key} {name}={value}: {d.Outcome} {d.Rule}");
                        tried++;
                    }
            }
            True(tried > 1000, "too few cases: " + tried);
        });
        T("boundary: arguments that share a name with a server field do not set it", () =>
        {
            var s = Server("ask");
            var search = J("""{"projectId":"prj_web","query":"x","mode":"regex"}""");
            var r = PolicyRequestBuilder.Build(Config.Value, s, "search.code", search);
            SameServerFields(r, s, "search.code mode");
            True(r.Mode == "ask", "mode");
            var spawn = J("""{"role":"coder","task":"t","tools":["fs.read"],"budgetUsd":0.01,"maxSteps":10}""");
            var late = Server() with { Budget = new BudgetInfo(0.01, 0.5, 20, 20, 0) };
            True(engine.EvaluateCall(late, "agent.spawn", spawn).Rule == "budget.steps", "a model maxSteps must not raise the run's step limit");
            var plan = J("""{"summary":"s","steps":[{"title":"t","tool":"ask.user","tier":"T0","level":null,"needsApproval":false}],"limits":{"maxSteps":5,"budgetUsd":0.5}}""");
            var poor = Server() with { Budget = new BudgetInfo(0.01, 0.05, 1, 20, 0) };
            True(engine.EvaluateCall(poor, "plan.create", plan).Rule == "budget.cost", "a model budget must not raise the run's cost limit");
        });
        T("boundary: the context decides, whatever the arguments say", () =>
        {
            var push = Samples["git.push"];
            True(engine.EvaluateCall(Server("ask"), "git.push", J(push)).Rule == "cap.mode", "ask mode");
            True(engine.EvaluateCall(Server("ask"), "git.push", With(push, "mode", "\"owner\"")).IsDeny, "mode smuggled");
            var tainted = Server() with { Origin = new OriginInfo("model", ["doc:readme.md"]) };
            True(engine.EvaluateCall(tainted, "fs.delete", J(Samples["fs.delete"])).Rule == "taint.injection", "taint");
            True(engine.EvaluateCall(tainted, "fs.delete", With(Samples["fs.delete"], "origin", "{\"kind\":\"user\",\"userIntent\":true}")).IsDeny, "origin smuggled");
            True(engine.EvaluateCall(Server(), "git.push", J(push)).Approval!.Kind == "tap_voice", "clean call");
        });
        T("boundary: missing context, tool or arguments deny", () =>
        {
            True(engine.EvaluateCall(null, "fs.read", J(Samples["fs.read"])).IsDeny, "no context");
            True(engine.EvaluateCall(Server(), null, J("{}")).IsDeny, "no tool");
            True(engine.EvaluateCall(Server(), "fs.read", default).Rule == "schema.invalid", "undefined args");
            True(engine.EvaluateCall(Server() with { Device = null! }, "fs.read", J(Samples["fs.read"])).IsDeny, "no device");
            var doc = JsonDocument.Parse(Samples["fs.read"]);
            var root = doc.RootElement;
            doc.Dispose();
            True(engine.EvaluateCall(Server(), "fs.read", root).IsDeny, "disposed args");
        });
        T("boundary: the built request keeps its own copy of the arguments", () =>
        {
            PolicyRequest r;
            using (var doc = JsonDocument.Parse(Samples["fs.read"])) r = PolicyRequestBuilder.Build(Config.Value, Server(), "fs.read", doc.RootElement);
            True(engine.Evaluate(r).Outcome == PolicyDecision.Allow, "args did not survive the source document");
        });
    }
}
