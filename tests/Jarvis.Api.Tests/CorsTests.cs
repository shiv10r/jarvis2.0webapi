using Jarvis.Api;
using Microsoft.Extensions.Configuration;

namespace Jarvis.Api.Tests;

/// <summary>Allowed web origins come from configuration; a wildcard or a malformed value never widens access.</summary>
internal static class CorsTests
{
    private static string[] Origins(string? value) =>
        JarvisApp.AllowedOrigins(new ConfigurationBuilder().AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { ["Jarvis:AllowedOrigins"] = value }).Build());

    public static Task Run()
    {
        Check.True(Origins(null).SequenceEqual(["http://localhost:5173", "http://127.0.0.1:5173"]), "default is the local dev origins");
        Check.True(Origins("https://jarvis.example.app").SequenceEqual(["https://jarvis.example.app"]), "one configured origin");
        Check.True(Origins(" https://a.app , https://b.app/ ").SequenceEqual(["https://a.app", "https://b.app"]), "list is trimmed and trailing slash removed");
        Check.True(Origins("*").SequenceEqual(["http://localhost:5173", "http://127.0.0.1:5173"]), "a wildcard is refused and falls back to the default");
        Check.True(Origins("https://ok.app,*").SequenceEqual(["https://ok.app"]), "a wildcard inside a list is dropped");
        Check.True(Origins("javascript:alert(1),ftp://x.y,not a url,https://ok.app/path").Length == 0 || Origins("javascript:alert(1),ftp://x.y,not a url,https://ok.app/path").SequenceEqual(["http://localhost:5173", "http://127.0.0.1:5173"]), "malformed values and paths are ignored");
        return Task.CompletedTask;
    }
}
