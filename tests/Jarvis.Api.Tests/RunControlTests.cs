using Jarvis.Api.Services;
using Jarvis.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class RunControlTests
{
    public static async Task StopRun(HttpClient http, string baseUrl)
    {
        var id = await RunTests.Create(http);
        var key = Guid.NewGuid().ToString();
        using var stop = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/stop",
            new { reason = "voice" }, idempotencyKey: key));
        using var doc = await ApiAssert.ReadJson(stop, 202);
        Check.Equal("cancelling", ApiAssert.Get(doc.RootElement, "status").GetString(), "stop status");

        using var replay = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/stop",
            new { reason = "voice" }, idempotencyKey: key));
        using var replayDoc = await ApiAssert.ReadJson(replay, 202);
        Check.Equal("cancelling", ApiAssert.Get(replayDoc.RootElement, "status").GetString(), "stop replay");

        using var ended = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/stop",
            new { reason = "button" }, idempotencyKey: Guid.NewGuid().ToString()));
        using var endedDoc = await ApiAssert.Problem(ended, 409, "run_not_active");

        await Task.Delay(100);
        using var get = await http.GetAsync("/api/v1/runs/" + id);
        using var getDoc = await ApiAssert.ReadJson(get, 200);
        Check.Equal("cancelled", ApiAssert.Get(getDoc.RootElement, "status").GetString(), "cancelled status");
        using var events = await http.GetAsync("/api/v1/runs/" + id + "/events?afterSeq=0");
        using var eventsDoc = await ApiAssert.ReadJson(events, 200);
        var last = ApiAssert.Get(eventsDoc.RootElement, "items").EnumerateArray().Last();
        Check.Equal("cancelled", ApiAssert.Get(ApiAssert.Get(last, "data"), "status").GetString(), "cancel event");

        using var audit = await http.GetAsync("/api/v1/audit?runId=" + id + "&kind=stop");
        using var auditDoc = await ApiAssert.ReadJson(audit, 200);
        Check.True(ApiAssert.Get(auditDoc.RootElement, "items").EnumerateArray().Any(), "stop audited");
    }

    public static async Task UndoRun(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var id = await RunTests.Create(http);
        var store = services.GetRequiredService<RunStore>();
        var now = DateTimeOffset.UtcNow;
        store.UpsertStep(id, new StepUpdatedData("stp_good", "succeeded", now, now,
            new Snapshot("git", "a1b2c3d"), null));
        store.UpsertStep(id, new StepUpdatedData("stp_bad", "succeeded", now, now, null, null));

        using var explicitUndo = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/undo",
            new { stepId = "stp_good" }));
        using var doc = await ApiAssert.ReadJson(explicitUndo, 202);
        var firstUndo = ApiAssert.Get(doc.RootElement, "undoStepId").GetString()!;
        Check.True(firstUndo.StartsWith("stp_"), "undo step id prefix");

        using var lastUndo = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/undo",
            new { }));
        using var lastDoc = await ApiAssert.ReadJson(lastUndo, 202);
        var secondUndo = ApiAssert.Get(lastDoc.RootElement, "undoStepId").GetString()!;
        Check.True(secondUndo.StartsWith("stp_") && secondUndo != firstUndo, "last snapshot undo");

        using var noSnapshot = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/" + id + "/undo",
            new { stepId = "stp_bad" }));
        using var conflict = await ApiAssert.Problem(noSnapshot, 409, "conflict");

        using var missing = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs/run_missing/undo",
            new { }));
        using var missingDoc = await ApiAssert.Problem(missing, 404, "not_found");

        using var audit = await http.GetAsync("/api/v1/audit?runId=" + id + "&kind=undo");
        using var auditDoc = await ApiAssert.ReadJson(audit, 200);
        var entries = ApiAssert.Get(auditDoc.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(2, entries.Count, "undo audit entries");
        Check.True(ApiAssert.Get(ApiAssert.Get(entries[0], "restore"), "kind").GetString() == "git", "restore ref");
    }
}
