using System.Net.Http.Json;
using System.Text.Json;
using Jarvis.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class SecurityFixTests
{
    public static async Task PinMethodCannotUseTap(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var store = services.GetRequiredService<ApprovalStore>();
        var approval = store.Seed("pin", "n_pin_tap_1");
        using var res = await Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" },
            "dev_desktop_pin_tap", "desktop");
        using var doc = await ApiAssert.Problem(res, 400, "validation_failed");
        Check.True(ApiAssert.Get(doc.RootElement, "errors").TryGetProperty("proof.method", out _), "proof.method error");
        Check.Equal("pending", store.Get(approval.Id)!.Status, "PIN approval stays pending");
    }

    public static async Task WrongNonceDoesNotCancelTheApproval(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var store = services.GetRequiredService<ApprovalStore>();
        var approval = store.Seed("tap", "n_wrong_1");
        using var bad = await Decide(http, approval.Id, "approve", "not-the-nonce", new { method = "tap" });
        Check.Equal(409, (int)bad.StatusCode, "wrong nonce is a conflict");
        Check.Equal("pending", store.Get(approval.Id)!.Status, "a wrong nonce must leave the approval pending");
        using var good = await Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" });
        Check.Equal(200, (int)good.StatusCode, "the right nonce still decides it");
    }

    public static async Task ParallelApprovalsMintOneGrant(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var store = services.GetRequiredService<ApprovalStore>();
        var approval = store.Seed("tap", "n_parallel_1");
        var before = store.GrantCount;
        var first = Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" });
        var second = Decide(http, approval.Id, "approve", approval.Nonce, new { method = "tap" });
        var responses = await Task.WhenAll(first, second);

        var approved = 0;
        var conflicts = 0;
        foreach (var res in responses)
        {
            if ((int)res.StatusCode == 200)
            {
                approved++;
                using var doc = await ApiAssert.ReadJson(res, 200);
                Check.Equal("approved", ApiAssert.Get(doc.RootElement, "status").GetString(), "winner status");
            }
            else
            {
                conflicts++;
                using var doc = await ApiAssert.Problem(res, 409, "approval_used");
                Check.True(doc.RootElement.TryGetProperty("title", out _), "loser problem title");
            }
        }

        Check.Equal(1, approved, "exactly one approval wins");
        Check.Equal(1, conflicts, "exactly one conflict");
        Check.Equal(before + 1, store.GrantCount, "exactly one grant minted");
    }

    public static Task PinLockoutIsPerOwnerDeviceAndClockDriven()
    {
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var config = new ConfigurationManager();
        config["Jarvis:OwnerPin"] = "123456";
        var store = new ApprovalStore(config, () => now);

        Check.True(store.VerifyPin("123456"), "salted PIN verifies");
        Check.True(!store.VerifyPin("000000"), "wrong PIN rejected");
        for (var i = 0; i < 3; i++) store.RecordPinFailure("usr_owner", "dev_lock_a");

        Check.True(store.PinLocked("usr_owner", "dev_lock_a", out var retryAfter), "owner device locks");
        Check.True(retryAfter > 0, "Retry-After is positive");
        Check.True(store.PinLocked("usr_owner", "dev_lock_b", out _), "a fresh device id does not reset the owner's lockout");
        Check.True(!store.PinLocked("usr_other", "dev_lock_a", out _), "other owner is not locked");

        now = now.AddMinutes(15);
        Check.True(!store.PinLocked("usr_owner", "dev_lock_a", out retryAfter), "clock expiry unlocks");
        Check.Equal(0, retryAfter, "expired lock has no retry delay");

        // Escalation: the second lockout is twice as long, the third twice again, and only a correct PIN resets it.
        for (var i = 0; i < 3; i++) store.RecordPinFailure("usr_owner", "dev_lock_a");
        Check.True(store.PinLocked("usr_owner", "dev_lock_a", out var second), "second lockout");
        Check.True(second > 25 * 60 && second <= 30 * 60, "the second lock is about 30 minutes, was " + second + " s");
        now = now.AddMinutes(30);
        Check.True(!store.PinLocked("usr_owner", "dev_lock_a", out _), "second lock expires");
        for (var i = 0; i < 3; i++) store.RecordPinFailure("usr_owner", "dev_lock_a");
        Check.True(store.PinLocked("usr_owner", "dev_lock_a", out var third) && third > 55 * 60, "the third lock is about 60 minutes, was " + third + " s");
        now = now.AddMinutes(60);
        store.ClearPinFailures("usr_owner", "dev_lock_a"); // a correct PIN
        for (var i = 0; i < 3; i++) store.RecordPinFailure("usr_owner", "dev_lock_a");
        Check.True(store.PinLocked("usr_owner", "dev_lock_a", out var reset) && reset <= 15 * 60, "a correct PIN resets the escalation, lock was " + reset + " s");
        return Task.CompletedTask;
    }

    public static async Task IdempotencyReplayAndReuse(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var key = Guid.NewGuid().ToString();
        var body = NewRunBody("same body");
        using var first = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", body,
            idempotencyKey: key));
        using var firstDoc = await ApiAssert.ReadJson(first, 202);
        var runId = ApiAssert.Get(firstDoc.RootElement, "runId").GetString()!;

        using var replay = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", body,
            idempotencyKey: key));
        using var replayDoc = await ApiAssert.ReadJson(replay, 202);
        Check.Equal(runId, ApiAssert.Get(replayDoc.RootElement, "runId").GetString(), "replay returns cached run");

        using var reused = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs",
            NewRunBody("different body"), idempotencyKey: key));
        using var problem = await ApiAssert.Problem(reused, 422, "idempotency_key_reused");
        Check.True(problem.RootElement.TryGetProperty("title", out _), "reuse problem title");
    }

    public static Task IdempotencyResponseCacheRules()
    {
        foreach (var ok in new[] { 200, 202, 400, 404, 422 }) Check.True(IdempotencyStore.IsCacheable(ok), ok + " cacheable");
        foreach (var no in new[] { 301, 500, 503 }) Check.True(!IdempotencyStore.IsCacheable(no), no + " not cacheable");

        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var store = new IdempotencyStore(() => now);
        var body = new byte[] { 1, 2, 3 };
        var hash = IdempotencyStore.HashBody(body);
        store.Put("idem", new CachedResponse(202, "application/json", body, hash, "42"));
        Check.True(store.TryGet("idem", hash, out var cached), "fresh entry is returned");
        Check.Equal(202, cached.Status, "cached status");
        Check.Equal("42", cached.RetryAfter, "cached Retry-After");
        store.Observe("idem", hash);
        Check.True(store.HasDifferentBody("idem", IdempotencyStore.HashBody([4, 5, 6])), "different body detected");

        store.Observe("noncacheable", hash);
        Check.True(!store.TryGet("noncacheable", hash, out _), "observed non-cacheable key has no cached response");
        Check.True(store.HasDifferentBody("noncacheable", IdempotencyStore.HashBody([4, 5, 6])),
            "non-cacheable key still detects body reuse");

        now = now.AddHours(25);
        Check.True(!store.TryGet("idem", hash, out _), "entry expires after 24 hours");
        return Task.CompletedTask;
    }

    private static object NewRunBody(string text) => new
    {
        clientRequestId = "idem_" + Guid.NewGuid().ToString("N"),
        projectId = "prj_web",
        mode = "code",
        input = new { kind = "text", text }
    };

    private static Task<HttpResponseMessage> Decide(HttpClient http, string id, string decision, string nonce,
        object proof, string? deviceId = null, string? deviceKind = null) =>
        http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/approvals/" + id + "/decision",
            new { decision, nonce, proof }, deviceId, deviceKind));
}
