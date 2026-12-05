using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>Security headers on every response; no caching of API data; HSTS only over a secure connection.</summary>
internal static class HardeningTests
{
    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS hardening: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL hardening: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        string Header(HttpResponseMessage r, string name) => r.Headers.TryGetValues(name, out var v) ? string.Join(",", v) : "";

        await T("every response carries the protective headers", async () =>
        {
            foreach (var path in new[] { "/health", "/api/v1/runs", "/nothing-here" })
            {
                using var r = await http.GetAsync(path);
                True(Header(r, "X-Content-Type-Options") == "nosniff", path + ": nosniff missing");
                True(Header(r, "X-Frame-Options") == "DENY", path + ": frame option missing");
                True(Header(r, "Referrer-Policy") == "no-referrer", path + ": referrer policy missing");
                True(Header(r, "Content-Security-Policy").Contains("default-src 'none'"), path + ": CSP missing");
            }
        });

        await T("API responses are never cached", async () =>
        {
            using var api = await http.GetAsync("/api/v1/runs");
            True(Header(api, "Cache-Control").Contains("no-store"), "API data may be cached: " + Header(api, "Cache-Control"));
        });

        await T("HSTS is sent only on a secure request", async () =>
        {
            using var plain = await http.GetAsync("/health");
            True(Header(plain, "Strict-Transport-Security") == "", "HSTS sent over plain http");
            var req = new HttpRequestMessage(HttpMethod.Get, "/health");
            req.Headers.Add("X-Forwarded-Proto", "https");
            using var secure = await http.SendAsync(req);
            True(Header(secure, "Strict-Transport-Security").StartsWith("max-age="), "HSTS missing behind TLS");
        });

        await T("errors keep the headers too", async () =>
        {
            using var bad = await http.PostAsync("/api/v1/runs", new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json"));
            True((int)bad.StatusCode >= 400, "expected an error status, got " + (int)bad.StatusCode);
            True(Header(bad, "X-Content-Type-Options") == "nosniff", "error response lost its headers");
        });

        await T("in local mode only requests addressed to this computer are answered", async () =>
        {
            async Task<int> Status(string host)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
                request.Headers.Host = host;
                using var r = await http.SendAsync(request);
                return (int)r.StatusCode;
            }
            var port = http.BaseAddress!.Port;
            foreach (var mine in new[] { $"127.0.0.1:{port}", $"localhost:{port}", "LOCALHOST", $"[::1]:{port}" })
                True(await Status(mine) == 200, "refused this computer: " + mine);
            foreach (var other in new[] { $"rebind.attacker.example:{port}", "localhost.attacker.example", "192.168.1.20:5080", "127.0.0.1.nip.io" })
                True(await Status(other) == 421, "answered another name: " + other);
        });

        await app.StopAsync();
        return failed;
    }
}
