using System.Text;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>The text-to-speech endpoint: auth, limits, error mapping and the no-key answer. The stub voice is used, so nothing leaves the machine.</summary>
internal static class SpeakTests
{
    private const string Owner = "owner-secret-speak-5c19";
    private const string Demo = "demo-token-speak-71aa";

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS speak: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL speak: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        static async Task<(int Status, string Body, string? Type)> Send(HttpClient http, string json, string? token = null)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/voice/speak") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (token is not null) req.Headers.Add("Authorization", "Bearer " + token);
            using var res = await http.SendAsync(req);
            return ((int)res.StatusCode, await res.Content.ReadAsStringAsync(), res.Content.Headers.ContentType?.MediaType);
        }

        var mock = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Speaker=stub"]);
        await mock.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(mock.Urls.First()) };

        await T("text comes back as audio", async () =>
        {
            var (s, b, t) = await Send(http, "{\"text\":\"Hello there.\"}");
            True(s == 200 && t == "audio/wav" && b.Contains("Hello there."), $"{s} {t} {b}");
        });

        await T("a missing, empty or non-string text is 400 and text over 1,000 characters is 413", async () =>
        {
            foreach (var bad in new[] { "{}", "{\"text\":\"   \"}", "{\"text\":5}", "not json", "[1]" })
                True((await Send(http, bad)).Status == 400, "accepted: " + bad);
            True((await Send(http, "{\"text\":\"" + new string('a', Endpoints.SpeakEndpoints.MaxChars + 1) + "\"}")).Status == 413, "long text accepted");
            True((await Send(http, "{\"text\":\"" + new string('a', 9000) + "\"}")).Status == 413, "huge body accepted");
        });

        await mock.StopAsync();

        await T("a provider failure is a 502 tts_failed that passes on no provider detail", async () =>
        {
            var failing = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Speaker=stub-fail"]);
            await failing.StartAsync();
            using var fh = new HttpClient { BaseAddress = new Uri(failing.Urls.First()) };
            var (s, b, _) = await Send(fh, "{\"text\":\"hi\"}");
            await failing.StopAsync();
            True(s == 502 && b.Contains("tts_failed"), $"{s} {b}");
            True(!b.Contains("groq") && !b.Contains("cannot reach"), "provider detail was passed on: " + b);
        });

        var prod = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", "--Jarvis:Speaker=stub", "--Jarvis:SpeakCallsPerMinute=3", "--Jarvis:SpeakCharsPerDay=100", "--GROQ_API_KEY=", "--ELEVENLABS_API_KEY="]); // blank keys: this test must never reach a real voice service
        await prod.StartAsync();
        using var p = new HttpClient { BaseAddress = new Uri(prod.Urls.First()) };

        await T("no token is 401 and the demo token is 403", async () =>
        {
            True((await Send(p, "{\"text\":\"hi\"}")).Status == 401, "anonymous allowed");
            True((await Send(p, "{\"text\":\"hi\"}", Demo)).Status == 403, "demo allowed");
        });

        await T("the stub cannot be switched on outside the mock environment: without a key the owner gets a clear 503", async () =>
        {
            var (s, b, _) = await Send(p, "{\"text\":\"hi\"}", Owner);
            True(s == 503 && b.Contains("tts_unavailable"), $"{s} {b}");
            True(!b.Contains(Owner), "token echoed");
        });

        await T("calls are rate limited per user", async () =>
        {
            var last = 0;
            for (var i = 0; i < 6; i++) last = (await Send(p, "{\"text\":\"hi\"}", Owner)).Status;
            True(last == 429, "status was " + last);
        });

        await prod.StopAsync();

        await T("a daily character budget stops paid use even under the per-minute limit", async () =>
        {
            var b = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", "--Jarvis:Speaker=stub", "--Jarvis:SpeakCharsPerDay=50", "--GROQ_API_KEY=", "--ELEVENLABS_API_KEY="]);
            await b.StartAsync();
            using var bh = new HttpClient { BaseAddress = new Uri(b.Urls.First()) };
            var text = "{\"text\":\"" + new string('a', 30) + "\"}";
            var first = await Send(bh, text, Owner);
            var second = await Send(bh, text, Owner);
            await b.StopAsync();
            True(first.Status == 503 && second.Status == 429, $"first {first.Status}, second {second.Status}"); // 503: no key (budget not yet used up); 429: the budget of 50 characters is gone
        });
        await T("with a Groq key and no Jarvis:TtsProvider the paid server voice stays off (the free browser voice speaks)", async () =>
        {
            var b = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", "--GROQ_API_KEY=not-a-real-key-for-tests"]);
            await b.StartAsync();
            using var bh = new HttpClient { BaseAddress = new Uri(b.Urls.First()) };
            var (s, body, _) = await Send(bh, "{\"text\":\"hi\"}", Owner);
            await b.StopAsync();
            True(s == 503 && body.Contains("tts_unavailable"), $"{s} {body}");
        });
        return failed;
    }
}
