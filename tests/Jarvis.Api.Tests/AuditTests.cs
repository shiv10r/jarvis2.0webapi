using Jarvis.Api.Services;
using Jarvis.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class AuditTests
{
    public static async Task AuditFiltersAndCursor(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var audit = services.GetRequiredService<AuditStore>();
        var runId = "run_audit_filter";
        audit.Add(AuditStore.Entry("stop", new AuditActor("user", "usr_owner"), "stopped run", runId));
        audit.Add(AuditStore.Entry("undo", new AuditActor("user", "usr_owner"), "undid step", runId));

        using var page1 = await http.GetAsync("/api/v1/audit?runId=" + runId + "&limit=1");
        using var doc1 = await ApiAssert.ReadJson(page1, 200);
        var items1 = ApiAssert.Get(doc1.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, items1.Count, "audit first page");
        Check.Equal("undo", ApiAssert.Get(items1[0], "kind").GetString(), "newest audit first");
        Check.Equal(runId, ApiAssert.Get(items1[0], "runId").GetString(), "audit run filter");
        Check.True(ApiAssert.Get(items1[0], "id").GetString()!.StartsWith("aud_"), "audit id prefix");
        var cursor = ApiAssert.Get(doc1.RootElement, "nextCursor").GetString()!;

        using var page2 = await http.GetAsync("/api/v1/audit?runId=" + runId + "&limit=1&cursor=" +
                                              Uri.EscapeDataString(cursor));
        using var doc2 = await ApiAssert.ReadJson(page2, 200);
        var items2 = ApiAssert.Get(doc2.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, items2.Count, "audit second page");
        Check.Equal("stop", ApiAssert.Get(items2[0], "kind").GetString(), "audit second kind");

        using var byKind = await http.GetAsync("/api/v1/audit?runId=" + runId + "&kind=undo");
        using var kindDoc = await ApiAssert.ReadJson(byKind, 200);
        var kindItems = ApiAssert.Get(kindDoc.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, kindItems.Count, "audit kind filter");

        using var invalid = await http.GetAsync("/api/v1/audit?kind=nope");
        using var invalidDoc = await ApiAssert.Problem(invalid, 400, "validation_failed");

        using var post = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/audit", new { }));
        Check.Equal(405, (int)post.StatusCode, "audit append-only");
        using var delete = await http.SendAsync(ApiAssert.Plain(HttpMethod.Delete, "/api/v1/audit/aud_x"));
        Check.Equal(404, (int)delete.StatusCode, "audit no delete route");
    }
}
