using System.Net.Http.Json;
using System.Text.Json;

namespace Jarvis.Api.Tests;

internal static class ApiAssert
{
    public static async Task<JsonDocument> ReadJson(HttpResponseMessage res, int status)
    {
        Check.Equal(status, (int)res.StatusCode, "status");
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
    }

    public static async Task<JsonDocument> Problem(HttpResponseMessage res, int status, string code)
    {
        Check.Equal(status, (int)res.StatusCode, "status");
        Check.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType, "content type");
        var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Check.Equal(code, Get(doc.RootElement, "code").GetString(), "problem code");
        return doc;
    }

    public static JsonElement Get(JsonElement element, string name)
    {
        Check.True(element.TryGetProperty(name, out var value), "missing field " + name);
        return value;
    }

    public static HttpRequestMessage Request(HttpMethod method, string url, object body, string? deviceId = null,
        string? deviceKind = null, string? auth = null, string? idempotencyKey = null)
    {
        var request = Plain(method, url, deviceId, deviceKind, auth, idempotencyKey);
        request.Content = JsonContent.Create(body);
        return request;
    }

    public static HttpRequestMessage Plain(HttpMethod method, string url, string? deviceId = null,
        string? deviceKind = null, string? auth = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (deviceId is not null) request.Headers.Add("X-Device-Id", deviceId);
        if (deviceKind is not null) request.Headers.Add("X-Device-Kind", deviceKind);
        if (auth is not null) request.Headers.Add("Authorization", auth);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return request;
    }
}
