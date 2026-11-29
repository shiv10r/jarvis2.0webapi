using System.Net.Http.Json;
using System.Text.Json;

namespace Jarvis.Api.Tests;

internal static class RunTests
{
    private static readonly object ValidBody = new
    {
        clientRequestId = "c0d1e2f3",
        projectId = "prj_web",
        mode = "code",
        input = new { kind = "text", text = "run the tests and tell me what failed" },
    };

    public static async Task<string> Create(HttpClient http)
    {
        var res = await http.PostAsJsonAsync("/api/v1/runs", ValidBody);
        Check.Equal(202, (int)res.StatusCode, "create status");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var r = doc.RootElement;
        var id = r.GetProperty("runId").GetString()!;
        Check.True(id.StartsWith("run_"), "runId prefix");
        Check.Equal("queued", r.GetProperty("status").GetString(), "status");
        Check.Equal("code", r.GetProperty("mode").GetString(), "mode");
        Check.Equal("run:" + id, r.GetProperty("hubGroup").GetString(), "hubGroup");
        return id;
    }

    public static async Task CreateRun(HttpClient http, string baseUrl) => await Create(http);

    public static async Task CreateRunInvalid(HttpClient http, string baseUrl)
    {
        var res = await http.PostAsJsonAsync("/api/v1/runs", new { mode = "nope", input = new { kind = "text", text = "" } });
        Check.Equal(400, (int)res.StatusCode, "status");
        Check.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType, "content type");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Check.Equal("validation_failed", doc.RootElement.GetProperty("code").GetString(), "code");
        Check.True(doc.RootElement.GetProperty("errors").TryGetProperty("mode", out _), "errors.mode");
    }

    public static async Task GetRun(HttpClient http, string baseUrl)
    {
        var id = await Create(http);
        var res = await http.GetAsync("/api/v1/runs/" + id);
        Check.Equal(200, (int)res.StatusCode, "get status");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var r = doc.RootElement;
        foreach (var f in new[] { "id", "projectId", "mode", "status", "title", "createdAt", "endedAt", "usage", "plan", "steps", "branch" })
            Check.True(r.TryGetProperty(f, out _), "field " + f);
        Check.Equal(id, r.GetProperty("id").GetString(), "id");
        Check.Equal("prj_web", r.GetProperty("projectId").GetString(), "projectId");

        var missing = await http.GetAsync("/api/v1/runs/run_missing");
        Check.Equal(404, (int)missing.StatusCode, "404 status");
        using var p = JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        Check.Equal("not_found", p.RootElement.GetProperty("code").GetString(), "404 code");
    }

    public static async Task Events(HttpClient http, string baseUrl)
    {
        var id = await Create(http);
        await Task.Delay(1000); // stub driver finishes in ~600 ms
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"/api/v1/runs/{id}/events?afterSeq=0"));
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Check.Equal(5, items.Count, "event count");
        for (var i = 0; i < items.Count; i++)
        {
            Check.Equal(i + 1, items[i].GetProperty("seq").GetInt32(), "seq");
            Check.Equal("run.status", items[i].GetProperty("type").GetString(), "type");
            Check.Equal(1, items[i].GetProperty("v").GetInt32(), "v");
        }
        Check.Equal("succeeded", items[^1].GetProperty("data").GetProperty("status").GetString(), "final status");
        Check.Equal(5, doc.RootElement.GetProperty("nextSeq").GetInt32(), "nextSeq");
    }
}
