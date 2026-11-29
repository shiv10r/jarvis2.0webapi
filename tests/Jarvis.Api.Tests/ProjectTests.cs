using Jarvis.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

internal static class ProjectTests
{
    public static async Task Projects(HttpClient http, string baseUrl, IServiceProvider services)
    {
        var runner = services.GetRequiredService<RunnerStore>().Add("owner-pc", "windows", "0.1");
        var key = Guid.NewGuid().ToString();
        var body = new
        {
            name = "jarvisv2.0webapp",
            runnerId = runner.Id,
            source = new { kind = "github", repo = "owner/jarvisv2.0webapp" },
            baseBranch = "devlop01"
        };
        using var created = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/projects", body,
            idempotencyKey: key));
        using var doc = await ApiAssert.ReadJson(created, 202);
        var root = doc.RootElement;
        var project = ApiAssert.Get(root, "project");
        var id = ApiAssert.Get(project, "id").GetString()!;
        var runId = ApiAssert.Get(root, "runId").GetString()!;
        Check.True(id.StartsWith("prj_"), "project id prefix");
        Check.True(runId.StartsWith("run_"), "scan run id prefix");
        Check.Equal("grp_jv2", ApiAssert.Get(project, "groupId").GetString(), "groupId");

        using var replay = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/projects", body,
            idempotencyKey: key));
        using var replayDoc = await ApiAssert.ReadJson(replay, 202);
        Check.Equal(id, ApiAssert.Get(ApiAssert.Get(replayDoc.RootElement, "project"), "id").GetString(),
            "idempotent project id");
        Check.Equal(runId, ApiAssert.Get(replayDoc.RootElement, "runId").GetString(), "idempotent scan run");

        using var list = await http.GetAsync("/api/v1/projects?limit=1");
        using var listDoc = await ApiAssert.ReadJson(list, 200);
        var items = ApiAssert.Get(listDoc.RootElement, "items").EnumerateArray().ToList();
        Check.Equal(1, items.Count, "projects page size");
        Check.Equal(id, ApiAssert.Get(items[0], "id").GetString(), "listed project");

        using var patch = await http.SendAsync(ApiAssert.Request(HttpMethod.Patch, "/api/v1/projects/" + id,
            new { commands = new { build = "npm run build", test = "npm test" } }));
        using var patchDoc = await ApiAssert.ReadJson(patch, 200);
        Check.True(ApiAssert.Get(ApiAssert.Get(patchDoc.RootElement, "commands"), "confirmed").GetBoolean(),
            "commands confirmed");

        using var duplicate = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/projects", body,
            idempotencyKey: Guid.NewGuid().ToString()));
        using var conflict = await ApiAssert.Problem(duplicate, 409, "conflict");

        using var invalid = await http.SendAsync(ApiAssert.Request(HttpMethod.Post, "/api/v1/projects",
            new { name = "x", runnerId = runner.Id, source = new { kind = "github" }, baseBranch = "devlop01" }));
        using var invalidDoc = await ApiAssert.Problem(invalid, 400, "validation_failed");
        Check.Equal("repo is required for github sources",
            ApiAssert.Get(ApiAssert.Get(invalidDoc.RootElement, "errors"), "source.repo")[0].GetString(),
            "errors.source.repo");

        using var missing = await http.GetAsync("/api/v1/projects/prj_missing");
        using var missingDoc = await ApiAssert.Problem(missing, 404, "not_found");
    }
}
