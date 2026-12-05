using System.Text.Json;
using System.Text.Json.Nodes;
using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;

namespace Jarvis.Agent.Tests;

/// <summary>Builds policy requests: a trusted phone in code mode with a healthy budget unless changed with "with".</summary>
static class Req
{
    public static PolicyEngine Engine => new(Config.Value);

    public static PolicyRequest Make(string tool, string args, string mode = "code", string? device = null)
    {
        var def = Config.Value.Tools.GetValueOrDefault(tool);
        return new PolicyRequest("run_1", "call_1", "usr_owner", ["owner"],
            new DeviceInfo("dev_1", device ?? (mode == "owner" ? "desktop" : "phone"), true), mode, "default",
            new ToolInfo(tool, null, null, def?.Destructive ?? false), J(args),
            new OriginInfo("model", []), new AgentInfo("agt_root", 0, null),
            new BudgetInfo(0.01, 0.5, 1, 20, 0), new RecentInfo(0, 0, false), null);
    }

    public static PolicyDecision Eval(PolicyRequest r) => Engine.Evaluate(r);
    public static PolicyDecision Eval(string tool, string args, string mode = "code") => Eval(Make(tool, args, mode));

    /// <summary>One valid, harmless call per tool. "name+flag" is the escalated form.</summary>
    public static readonly Dictionary<string, string> Samples = new()
    {
        ["fs.read"] = """{"projectId":"prj_web","path":"src/a.ts"}""",
        ["fs.list"] = """{"projectId":"prj_web","path":"src"}""",
        ["fs.write"] = """{"projectId":"prj_web","path":"src/a.ts","content":"x"}""",
        ["fs.patch"] = """{"projectId":"prj_web","path":"src/a.ts","edits":[{"oldText":"a","newText":"b"}]}""",
        ["fs.delete"] = """{"projectId":"prj_web","paths":["src/a.ts"],"dryRun":false,"confirmCount":1}""",
        ["shell.run"] = """{"projectId":"prj_web","command":"npm run lint"}""",
        ["shell.run+network"] = """{"projectId":"prj_web","command":"npm run lint","network":true}""",
        ["test.run"] = """{"projectId":"prj_web","command":"npm test"}""",
        ["build.run"] = """{"projectId":"prj_web"}""",
        ["search.code"] = """{"projectId":"prj_web","query":"login"}""",
        ["docs.search"] = """{"query":"login"}""",
        ["git.status"] = """{"projectId":"prj_web"}""",
        ["git.diff"] = """{"projectId":"prj_web","against":"devlop01"}""",
        ["git.commit"] = """{"projectId":"prj_web","message":"fix: login","paths":["src/a.ts"]}""",
        ["git.push"] = """{"projectId":"prj_web","branch":"jarvis/fix-login-test"}""",
        ["pr.open"] = """{"projectId":"prj_web","title":"Fix","body":"ok"}""",
        ["pkg.install"] = """{"projectId":"prj_web","manager":"npm","packages":[]}""",
        ["net.fetch"] = """{"projectId":"prj_web","url":"https://registry.npmjs.org/vitest"}""",
        ["web.fetch"] = """{"url":"https://learn.microsoft.com/dotnet"}""",
        ["web.search"] = """{"query":"signalr"}""",
        ["browser.open"] = """{"url":"https://www.irctc.co.in/nget/train-search"}""",
        ["browser.act"] = """{"pageId":"pg_1","action":"type","ref":"e12","text":"Pune"}""",
        ["browser.act+submit"] = """{"pageId":"pg_1","action":"click","ref":"e13","submit":true}""",
        ["ask.user"] = """{"question":"Which file?"}""",
        ["plan.create"] = """{"summary":"Ask","steps":[{"title":"Ask","tool":"ask.user","tier":"T0","level":null,"needsApproval":false}],"limits":{"maxSteps":5,"budgetUsd":0.05}}""",
        ["agent.spawn"] = """{"role":"researcher","task":"look","tools":["fs.read"],"budgetUsd":0.01}""",
        ["mail.search"] = """{"query":"PNR"}""",
        ["mail.draft"] = """{"to":["friend@example.com"],"subject":"Hi","body":"Lunch?"}""",
        ["mail.send"] = """{"draftId":"drf_1"}""",
        ["calendar.list"] = """{"from":"2026-11-28","to":"2026-11-29"}""",
        ["calendar.add"] = """{"title":"Lunch","start":"2026-11-29T13:00:00+05:30","end":"2026-11-29T14:00:00+05:30"}""",
        ["handoff.prepare"] = """{"service":"irctc","url":"https://www.irctc.co.in/nget/train-search","summary":"Pune to Delhi","fields":[{"label":"From","value":"Pune"}]}""",
        ["host.read"] = """{"path":"D:/notes/todo.txt"}""",
        ["host.exec"] = """{"command":"git --version","cwd":"D:/code"}""",
    };

    public static PolicyRequest Sample(string key, string mode = "code", string? device = null)
        => Make(key.Split('+')[0], Samples[key], mode, device);

    public static string Json(object o) => JsonSerializer.Serialize(o);

    /// <summary>"allow", the approval kind, or the deny rule id.</summary>
    public static string Short(PolicyDecision d) => d.Outcome switch
    {
        PolicyDecision.Allow => "allow",
        PolicyDecision.RequireApproval => d.Approval!.Kind,
        _ => d.Rule,
    };

    public static void Expect(PolicyRequest r, string want, string what, PolicyEngine? engine = null)
    {
        var d = (engine ?? Engine).Evaluate(r);
        True(Short(d) == want, $"{what}: wanted {want}, got {d.Outcome} {d.Rule} ({d.Reason})");
    }

    /// <summary>policy.json with an edit applied, as text.</summary>
    public static string Mutated(Action<JsonObject> edit)
    {
        var node = JsonNode.Parse(File.ReadAllText(PolicyPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!.AsObject();
        edit(node);
        return node.ToJsonString();
    }
}
