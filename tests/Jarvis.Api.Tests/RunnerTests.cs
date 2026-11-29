namespace Jarvis.Api.Tests;

internal static class RunnerTests
{
    public static async Task PairListRevoke(HttpClient http, string baseUrl)
    {
        using var issueReq = ApiAssert.Plain(HttpMethod.Post, "/api/v1/runners/pairing-codes", "dev_pair");
        using var issueRes = await http.SendAsync(issueReq);
        using var issueDoc = await ApiAssert.ReadJson(issueRes, 201);
        var code = ApiAssert.Get(issueDoc.RootElement, "code").GetString()!;
        Check.Equal(6, code.Length, "pairing code length");
        Check.True(ApiAssert.Get(issueDoc.RootElement, "qrPayload").GetString()!.Contains(code), "qr payload");

        using var res = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runners/pair",
            new { code, name = "owner-pc", os = "windows", version = "0.1.0" }, deviceId: "dev_pair"));
        using var doc = await ApiAssert.ReadJson(res, 201);
        var runnerId = ApiAssert.Get(doc.RootElement, "runnerId").GetString()!;
        var token = ApiAssert.Get(doc.RootElement, "runnerToken").GetString()!;
        Check.True(runnerId.StartsWith("rnr_"), "runnerId prefix");
        Check.True(token.StartsWith("rnt_"), "runner token prefix");

        using var listRes = await http.GetAsync("/api/v1/runners");
        using var listDoc = await ApiAssert.ReadJson(listRes, 200);
        var listed = ApiAssert.Get(listDoc.RootElement, "items").EnumerateArray()
            .First(x => ApiAssert.Get(x, "id").GetString() == runnerId);
        Check.True(ApiAssert.Get(listed, "online").GetBoolean(), "runner online");

        using var deleteRes = await http.SendAsync(ApiAssert.Plain(HttpMethod.Delete, "/api/v1/runners/" + runnerId));
        Check.Equal(204, (int)deleteRes.StatusCode, "revoke status");
        using var after = await http.GetAsync("/api/v1/runners");
        using var afterDoc = await ApiAssert.ReadJson(after, 200);
        var revoked = ApiAssert.Get(afterDoc.RootElement, "items").EnumerateArray()
            .First(x => ApiAssert.Get(x, "id").GetString() == runnerId);
        Check.True(!ApiAssert.Get(revoked, "online").GetBoolean(), "runner offline");

        using var invalid = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runners/pair",
            new { code = "123", name = "", os = "", version = "" }));
        using var invalidDoc = await ApiAssert.Problem(invalid, 400, "validation_failed");
        Check.True(ApiAssert.Get(ApiAssert.Get(invalidDoc.RootElement, "errors"), "code").ValueKind ==
            System.Text.Json.JsonValueKind.Array, "errors.code");
    }

    public static async Task PairingLockout(HttpClient http, string baseUrl)
    {
        var (app, lockHttp, _) = await TestServer.StartAsync();
        try
        {
            using var issueReq = ApiAssert.Plain(HttpMethod.Post, "/api/v1/runners/pairing-codes", "dev_lock");
            using var issueRes = await lockHttp.SendAsync(issueReq);
            using var issueDoc = await ApiAssert.ReadJson(issueRes, 201);
            var code = ApiAssert.Get(issueDoc.RootElement, "code").GetString()!;
            for (var i = 0; i < 5; i++)
            {
                using var wrong = await lockHttp.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runners/pair",
                    new { code = "000000", name = "pc", os = "windows", version = "0.1.0" },
                    deviceId: "dev_lock"));
                var expected = i == 4 ? 429 : 400;
                using var doc = await ApiAssert.Problem(wrong, expected, i == 4 ? "rate_limited" : "validation_failed");
                if (i == 4) Check.True(wrong.Headers.TryGetValues("Retry-After", out var values) && values.Any(),
                    "Retry-After header");
            }

            using var valid = await lockHttp.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runners/pair",
                new { code, name = "pc", os = "windows", version = "0.1.0" }, deviceId: "dev_lock"));
            using var locked = await ApiAssert.Problem(valid, 429, "rate_limited");
            Check.True(valid.Headers.TryGetValues("Retry-After", out var retry) && retry.Any(), "Retry-After on valid code");
        }
        finally { await TestServer.StopAsync(app, lockHttp); }
    }
}
