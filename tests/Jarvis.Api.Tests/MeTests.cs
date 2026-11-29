namespace Jarvis.Api.Tests;

internal static class MeTests
{
    public static async Task MeStub(HttpClient http, string baseUrl)
    {
        using var request = ApiAssert.Plain(HttpMethod.Get, "/api/v1/me", "dev_phone_1", "phone");
        using var res = await http.SendAsync(request);
        using var doc = await ApiAssert.ReadJson(res, 200);
        var root = doc.RootElement;
        Check.Equal("usr_owner", ApiAssert.Get(ApiAssert.Get(root, "user"), "id").GetString(), "user.id");
        Check.Equal("owner", ApiAssert.Get(ApiAssert.Get(root, "user"), "roles")[0].GetString(), "role");
        Check.Equal("phone", ApiAssert.Get(ApiAssert.Get(root, "device"), "kind").GetString(), "device.kind");
        Check.True(ApiAssert.Get(ApiAssert.Get(root, "device"), "trusted").GetBoolean(), "device.trusted");
        var modes = ApiAssert.Get(root, "allowedModes").EnumerateArray().Select(x => x.GetString()).ToList();
        Check.True(modes.SequenceEqual(["ask", "code", "build"]), "phone modes: " + string.Join(",", modes));
    }

    public static async Task MeRequiresTokenOutsideMock(HttpClient http, string baseUrl)
    {
        var (app, stagingHttp, _) = await TestServer.StartAsync("--Jarvis:Environment=staging");
        try
        {
            using var res = await stagingHttp.GetAsync("/api/v1/me");
            using var doc = await ApiAssert.Problem(res, 401, "unauthenticated");
            Check.Equal("Authentication required", ApiAssert.Get(doc.RootElement, "title").GetString(), "title");
        }
        finally { await TestServer.StopAsync(app, stagingHttp); }
    }
}
