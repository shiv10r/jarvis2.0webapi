using System.Text;
using System.Text.Json;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>The speech-to-text endpoint: limits, auth, the filler filter, and a clean answer when no key is set. No network is used.</summary>
internal static class VoiceTests
{
    private const string Owner = "owner-secret-voice-8b21";
    private const string Demo = "demo-token-voice-44d0";

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS voice: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL voice: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        static async Task<(int Status, string Body)> Send(HttpClient http, byte[] audio, string type = "audio/webm", string? token = null)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/voice/transcribe") { Content = new ByteArrayContent(audio) };
            req.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            if (token is not null) req.Headers.Add("Authorization", "Bearer " + token);
            using var res = await http.SendAsync(req);
            return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
        }

        var mock = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Transcriber=stub"]);
        await mock.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(mock.Urls.First()) };

        await T("a recording comes back as text", async () =>
        {
            var (s, b) = await Send(http, Encoding.UTF8.GetBytes("list the files"));
            True(s == 200 && JsonDocument.Parse(b).RootElement.GetProperty("text").GetString() == "list the files", $"{s} {b}");
        });

        await T("silence hallucinations are filtered to empty text", async () =>
        {
            var (s, b) = await Send(http, Encoding.UTF8.GetBytes("Thanks for watching."));
            True(s == 200 && JsonDocument.Parse(b).RootElement.GetProperty("text").GetString() == "", $"{s} {b}");
        });

        await T("a non-audio body is 415, an empty one 400, and one over 2 MB is 413", async () =>
        {
            True((await Send(http, [1, 2, 3], "application/json")).Status == 415, "json accepted");
            True((await Send(http, [])).Status == 400, "empty accepted");
            True((await Send(http, new byte[VoiceEndpointsLimit + 1])).Status == 413, "oversized accepted");
        });

        await mock.StopAsync();

        await T("a provider failure or timeout is a 502 transcription_failed that passes on no provider detail (not a 500)", async () =>
        {
            var failing = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Transcriber=stub-fail"]);
            await failing.StartAsync();
            using var fh = new HttpClient { BaseAddress = new Uri(failing.Urls.First()) };
            var (s, b) = await Send(fh, [1, 2, 3, 4]);
            await failing.StopAsync();
            True(s == 502 && b.Contains("transcription_failed"), $"{s} {b}");
            True(!b.Contains("groq") && !b.Contains("cannot reach"), "provider detail was passed on: " + b);
        });

        var prod = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", "--Jarvis:Transcriber=stub"]);
        await prod.StartAsync();
        using var p = new HttpClient { BaseAddress = new Uri(prod.Urls.First()) };

        await T("no token is 401 and the demo token is 403", async () =>
        {
            True((await Send(p, [1, 2, 3])).Status == 401, "anonymous allowed");
            True((await Send(p, [1, 2, 3], token: Demo)).Status == 403, "demo allowed");
        });

        await T("the stub cannot be switched on outside the mock environment, so without a key the owner gets a clear 503", async () =>
        {
            var (s, b) = await Send(p, [1, 2, 3], token: Owner);
            True(s == 503 && b.Contains("transcription_unavailable"), $"{s} {b}");
            True(!b.Contains(Owner), "token echoed");
        });

        await prod.StopAsync();
        return failed;
    }

    private const int VoiceEndpointsLimit = Jarvis.Api.Endpoints.VoiceEndpoints.MaxAudioBytes;
}
