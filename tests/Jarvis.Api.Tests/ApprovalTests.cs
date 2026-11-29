using Jarvis.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class ApprovalTests
{
    public static async Task TapDecision(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var approval = services.GetRequiredService<ApprovalStore>().Seed("tap", "n_tap_1");
        using var list = await http.GetAsync("/api/v1/approvals?status=pending");
        using var listDoc = await ApiAssert.ReadJson(list, 200);
        var items = ApiAssert.Get(listDoc.RootElement, "items").EnumerateArray().ToList();
        Check.True(items.Any(x => ApiAssert.Get(x, "id").GetString() == approval.Id), "approval listed");

        using var get = await http.GetAsync("/api/v1/approvals/" + approval.Id);
        using var getDoc = await ApiAssert.ReadJson(get, 200);
        Check.Equal("tap", ApiAssert.Get(getDoc.RootElement, "kind").GetString(), "approval kind");
        Check.Equal("pending", ApiAssert.Get(getDoc.RootElement, "status").GetString(), "approval status");

        using var decided = await Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" });
        using var doc = await ApiAssert.ReadJson(decided, 200);
        Check.Equal("approved", ApiAssert.Get(doc.RootElement, "status").GetString(), "decision status");
        var grant = ApiAssert.Get(doc.RootElement, "grant");
        Check.True(ApiAssert.Get(grant, "id").GetString()!.StartsWith("grt_"), "grant id");
        Check.True(ApiAssert.Get(grant, "singleUse").GetBoolean(), "grant singleUse");
        Check.True(!grant.TryGetProperty("token", out _), "grant token never returned");

        using var again = await Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" });
        using var used = await ApiAssert.Problem(again, 409, "approval_used");
        Check.True(ApiAssert.Get(used.RootElement, "title").GetString()!.Length > 0, "used title");
    }

    public static async Task ApprovalErrors(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var store = services.GetRequiredService<ApprovalStore>();
        var count = store.Seed("tap_count", "n_count_1", dryRunCount: 42);
        using var mismatch = await Decide(http, count.Id, "approve", count.Nonce,
            new { method = "tap", spokenCount = 41 });
        using var mismatchDoc = await ApiAssert.Problem(mismatch, 422, "count_mismatch");
        using var matched = await Decide(http, count.Id, "approve", count.Nonce,
            new { method = "tap", spokenCount = 42 });
        using var matchedDoc = await ApiAssert.ReadJson(matched, 200);
        Check.Equal("approved", ApiAssert.Get(matchedDoc.RootElement, "status").GetString(), "count approved");

        var expired = store.Seed("tap", "n_expired_1", expiresAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        using var expiredRes = await Decide(http, expired.Id, "approve", expired.Nonce, new { method = "tap" });
        using var expiredDoc = await ApiAssert.Problem(expiredRes, 409, "approval_expired");

        var changed = store.Seed("tap", "n_good_1");
        using var changedRes = await Decide(http, changed.Id, "approve", "n_bad_1", new { method = "tap" });
        using var changedDoc = await ApiAssert.Problem(changedRes, 409, "conflict");
        using var after = await http.GetAsync("/api/v1/approvals/" + changed.Id);
        using var afterDoc = await ApiAssert.ReadJson(after, 200);
        // Security review D-038: a wrong nonce must not void the approval (any token holder could cancel others' requests). It stays pending.
        Check.Equal("pending", ApiAssert.Get(afterDoc.RootElement, "status").GetString(), "preview changed leaves the approval pending");

        var denied = store.Seed("tap", "n_deny_1");
        using var denyRes = await Decide(http, denied.Id, "deny", denied.Nonce, new { method = "tap" });
        using var denyDoc = await ApiAssert.ReadJson(denyRes, 200);
        Check.Equal("denied", ApiAssert.Get(denyDoc.RootElement, "status").GetString(), "deny status");

        using var missing = await http.GetAsync("/api/v1/approvals/apr_missing");
        using var missingDoc = await ApiAssert.Problem(missing, 404, "not_found");
    }

    public static async Task PinErrors(HttpClient http, string baseUrl)
    {
        var (app, pinHttp, _) = await TestServer.StartAsync();
        try
        {
            var approval = app.Services.GetRequiredService<ApprovalStore>().Seed("pin", "n_pin_1");
            using var phone = await Decide(pinHttp, approval.Id, "approve", approval.Nonce,
                new { method = "pin", pin = "000000" }, deviceId: "dev_phone_pin", deviceKind: "phone");
            using var phoneDoc = await ApiAssert.Problem(phone, 403, "device_not_allowed");

            for (var i = 0; i < 3; i++)
            {
                using var wrong = await Decide(pinHttp, approval.Id, "approve", approval.Nonce,
                    new { method = "pin", pin = "000000" }, deviceId: "dev_desktop_pin", deviceKind: "desktop");
                var expected = i < 2 ? 422 : 429;
                using var doc = await ApiAssert.Problem(wrong, expected, i < 2 ? "pin_invalid" : "rate_limited");
                if (i == 2) Check.True(wrong.Headers.TryGetValues("Retry-After", out var values) && values.Any(),
                    "PIN lock Retry-After");
            }
        }
        finally { await TestServer.StopAsync(app, pinHttp); }
    }

    private static Task<HttpResponseMessage> Decide(HttpClient http, string id, string decision, string nonce,
        object proof, string? deviceId = null, string? deviceKind = null) =>
        http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/approvals/" + id + "/decision",
            new { decision, nonce, proof }, deviceId, deviceKind));
}
