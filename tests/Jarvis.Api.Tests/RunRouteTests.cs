using Jarvis.Api.Services;
using Jarvis.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class RunRouteTests
{
    private static readonly object ValidBody = new
    {
        clientRequestId = "c0d1e2f3-1111-4111-8111-111111111111",
        projectId = "prj_web",
        mode = "code",
        input = new { kind = "text", text = "list runs" }
    };

    public static async Task CapsAndOffline(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var runner = services.GetRequiredService<RunnerStore>().Add("offline-pc", "windows", "0.1", false);
        var project = new Project("prj_offline", "offline", runner.Id,
            new ProjectSource("local", null, "D:/code/x"), "devlop01", [],
            new ProjectCommands(null, null, false), null, DateTimeOffset.UtcNow);
        services.GetRequiredService<ProjectStore>().Add(project);
        var ownerBody = new { projectId = "prj_web", mode = "owner", input = new { kind = "text", text = "host task" } };
        using var phone = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", ownerBody,
            deviceId: "dev_phone_2", deviceKind: "phone"));
        using var phoneDoc = await ApiAssert.Problem(phone, 403, "device_not_allowed");

        using var demo = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", ValidBody,
            auth: "Bearer demo"));
        using var demoDoc = await ApiAssert.Problem(demo, 403, "mode_not_allowed");

        var offlineBody = new
        {
            projectId = project.Id, mode = "code", input = new { kind = "text", text = "use offline runner" }
        };
        using var offline = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", offlineBody));
        using var offlineDoc = await ApiAssert.Problem(offline, 503, "runner_offline");
    }

    public static async Task RunsListWithCursor(HttpClient http, string baseUrl)
    {
        var first = await Create(http, "c0d1e2f3-2222-4222-8222-222222222222");
        var second = await Create(http, "c0d1e2f3-3333-4333-8333-333333333333");
        await Task.Delay(900);
        using var page1 = await http.GetAsync("/api/v1/runs?projectId=prj_list&status=succeeded&limit=1");
        using var doc1 = await ApiAssert.ReadJson(page1, 200);
        var items1 = ApiAssert.Get(doc1.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, items1.Count, "first page size");
        var firstId = ApiAssert.Get(items1[0], "id").GetString();
        Check.True(firstId == first || firstId == second, "listed run id");
        var cursor = ApiAssert.Get(doc1.RootElement, "nextCursor").GetString()!;
        Check.True(cursor.Length > 0, "nextCursor present");

        using var page2 = await http.GetAsync("/api/v1/runs?projectId=prj_list&status=succeeded&limit=1&cursor=" +
                                              Uri.EscapeDataString(cursor));
        using var doc2 = await ApiAssert.ReadJson(page2, 200);
        var items2 = ApiAssert.Get(doc2.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, items2.Count, "second page size");
        Check.True(ApiAssert.Get(items2[0], "id").GetString() != firstId, "second page is different run");
    }

    private static async Task<string> Create(HttpClient http, string clientRequestId)
    {
        var body = new
        {
            clientRequestId,
            projectId = "prj_list",
            input = new { kind = "text", text = "list runs" }
        };
        using var res = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/runs", body));
        using var doc = await ApiAssert.ReadJson(res, 202);
        return ApiAssert.Get(doc.RootElement, "runId").GetString()!;
    }
}
