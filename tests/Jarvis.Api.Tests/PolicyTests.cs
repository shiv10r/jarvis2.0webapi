namespace Jarvis.Api.Tests;

internal static class PolicyTests
{
    public static async Task PolicyReadAndEvaluate(HttpClient http, string baseUrl)
    {
        using var read = await http.GetAsync("/api/v1/policy");
        using var view = await ApiAssert.ReadJson(read, 200);
        Check.Equal("2026-11-28.1", ApiAssert.Get(view.RootElement, "version").GetString(), "policy version");
        Check.Equal("T2", ApiAssert.Get(ApiAssert.Get(view.RootElement, "mode"), "code").GetString(), "code cap");
        Check.Equal("confirm", ApiAssert.Get(ApiAssert.Get(view.RootElement, "levels"), "A2").GetString(), "A2 level");

        using var evaluate = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy/evaluate",
            new
            {
                runId = "run_policy", callId = "tc_policy", mode = "code",
                tool = new { name = "git.push", tier = "T2", level = (string?)null, destructive = false },
                args = new { projectId = "prj_web", branch = "jarvis/fix" },
                origin = new { kind = "model", taintedBy = Array.Empty<string>() },
                budget = new { usedUsd = 0.01, limitUsd = 0.05, steps = 1, maxSteps = 20 },
                recent = new { deletesLast5m = 0, sendsLastHour = 0, newDomain = false }
            }));
        using var decision = await ApiAssert.ReadJson(evaluate, 200);
        Check.Equal("require_approval", ApiAssert.Get(decision.RootElement, "outcome").GetString(), "outcome");
        Check.Equal("tap_voice", ApiAssert.Get(ApiAssert.Get(decision.RootElement, "approval"), "kind").GetString(),
            "approval kind");

        using var blocked = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy/evaluate",
            new { mode = "code", tool = new { name = "git.force_push", tier = "T2" }, args = new { } }));
        using var blockedDoc = await ApiAssert.ReadJson(blocked, 200);
        Check.Equal("deny", ApiAssert.Get(blockedDoc.RootElement, "outcome").GetString(), "blocked outcome");
        Check.Equal("blocked.git_history", ApiAssert.Get(blockedDoc.RootElement, "rule").GetString(), "blocked rule");

        using var selfModify = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy/evaluate",
            new
            {
                mode = "owner", device = new { kind = "desktop", trusted = true },
                tool = new { name = "fs.write", tier = "T1" }, args = new { path = "src/Jarvis.Agent/Policy/policy.json" }
            }));
        using var selfModifyDoc = await ApiAssert.ReadJson(selfModify, 200);
        Check.Equal("blocked.self_modify", ApiAssert.Get(selfModifyDoc.RootElement, "rule").GetString(),
            "self modify rule");

        using var ownerPhone = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy/evaluate",
            new { mode = "owner", tool = new { name = "host.read", tier = "T3" }, args = new { } },
            deviceId: "dev_phone_policy", deviceKind: "phone"));
        using var ownerPhoneDoc = await ApiAssert.ReadJson(ownerPhone, 200);
        Check.Equal("cap.device", ApiAssert.Get(ownerPhoneDoc.RootElement, "rule").GetString(), "phone cap");

        using var demo = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy/evaluate",
            new { mode = "ask", tool = new { name = "fs.read", tier = "T0" }, args = new { } },
            auth: "Bearer demo"));
        using var demoDoc = await ApiAssert.Problem(demo, 403, "forbidden");

        using var write = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/policy",
            new { mode = "owner" }));
        Check.Equal(405, (int)write.StatusCode, "policy is read-only");
    }
}
