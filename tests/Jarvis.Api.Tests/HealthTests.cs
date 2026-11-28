using System.Text.Json;

namespace Jarvis.Api.Tests;

internal static class HealthTests
{
    public static Task Health(HttpClient http, string baseUrl) => Probe(http, "/health");

    public static Task ContractHealth(HttpClient http, string baseUrl) => Probe(http, "/api/v1/health");

    private static async Task Probe(HttpClient http, string path)
    {
        var res = await http.GetAsync(path);
        Check.Equal(200, (int)res.StatusCode, "status");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Check.Equal("ok", doc.RootElement.GetProperty("status").GetString(), "status field");
        Check.Equal("mock", doc.RootElement.GetProperty("environment").GetString(), "environment");
        Check.True(doc.RootElement.TryGetProperty("version", out _), "version present");
        Check.True(doc.RootElement.TryGetProperty("time", out _), "time present");
    }
}
