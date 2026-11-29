using Jarvis.Api;
using Microsoft.AspNetCore.Builder;

namespace Jarvis.Api.Tests;

internal static class TestServer
{
    public static async Task<(WebApplication App, HttpClient Http, string BaseUrl)> StartAsync(
        params string[] extraArgs)
    {
        var args = new List<string> { "--urls", "http://127.0.0.1:0" };
        args.AddRange(extraArgs);
        var app = JarvisApp.Build(args.ToArray());
        await app.StartAsync();
        var baseUrl = app.Urls.First();
        return (app, new HttpClient { BaseAddress = new Uri(baseUrl) }, baseUrl);
    }

    public static async Task StopAsync(WebApplication app, HttpClient http)
    {
        http.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
    }
}
