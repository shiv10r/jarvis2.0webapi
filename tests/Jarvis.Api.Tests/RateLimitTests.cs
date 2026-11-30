using System.Net.Http.Json;
using Jarvis.Api;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Tests;

/// <summary>Starting runs is rate limited per caller (each run can cost a model call) and the in-memory run store is capped.</summary>
internal static class RateLimitTests
{
    private const string Owner = "owner-secret-rl-41c9";
    private const string Demo = "demo-token-rl-8d02";

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS limits: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL limits: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("the gate lets `limit` through per window, then says how long to wait, then resets", () =>
        {
            var now = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
            var gate = new RateGate(() => now);
            var w = TimeSpan.FromMinutes(1);
            True(gate.TryTake("a", 2, w, out _) && gate.TryTake("a", 2, w, out _), "first two pass");
            True(!gate.TryTake("a", 2, w, out var wait) && wait is >= 1 and <= 60, "third is refused with a wait of " + wait);
            True(gate.TryTake("b", 2, w, out _), "another key is separate");
            now = now.AddSeconds(61);
            True(gate.TryTake("a", 2, w, out _), "a new window starts");
            return Task.CompletedTask;
        });

        await T("the run store keeps at most MaxRuns, dropping the oldest finished runs and never a running one", () =>
        {
            var store = new RunStore();
            var running = store.Create(new CreateRunRequest(null, null, "ask", new RunInput("text", "keep me")));
            for (var i = 0; i < RunStore.MaxRuns + 50; i++)
            {
                var r = store.Create(new CreateRunRequest(null, null, "ask", new RunInput("text", "r" + i)));
                store.AppendStatus(r.Id, "succeeded");
            }
            True(store.List(null, null).Count <= RunStore.MaxRuns + 1, "store grew to " + store.List(null, null).Count);
            True(store.Get(running.Id) is not null, "the unfinished run was dropped");
            return Task.CompletedTask;
        });

        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Driver=stub", "--Jarvis:Environment=production",
            $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", "--Jarvis:DemoRunsPerMinute=3", "--Jarvis:RunsPerMinute=6"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        async Task<HttpResponseMessage> Start(string token)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs") { Content = JsonContent.Create(new { mode = "ask", input = new { kind = "text", text = "hi" } }) };
            r.Headers.Add("Authorization", "Bearer " + token);
            return await http.SendAsync(r);
        }

        await T("a demo caller is limited, gets 429 with Retry-After, and the owner is unaffected", async () =>
        {
            for (var i = 0; i < 3; i++) { using var ok = await Start(Demo); True((int)ok.StatusCode == 202, "demo run " + i + " got " + (int)ok.StatusCode); }
            using var blocked = await Start(Demo);
            True((int)blocked.StatusCode == 429, "4th demo run got " + (int)blocked.StatusCode);
            True(blocked.Headers.Contains("Retry-After"), "no Retry-After header");
            using var owner = await Start(Owner);
            True((int)owner.StatusCode == 202, "owner got " + (int)owner.StatusCode);
        });

        await T("the owner is limited too, at the higher limit", async () =>
        {
            var codes = new List<int>();
            for (var i = 0; i < 8; i++) { using var r = await Start(Owner); codes.Add((int)r.StatusCode); }
            True(codes.Contains(429), "owner never limited: " + string.Join(",", codes));
        });

        await T("the MCP and voice endpoints are rate limited too", async () =>
        {
            var other = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", "--Jarvis:McpToken=mcp-rl-token-0123456789-abcdefghij-1",
                "--Jarvis:McpCallsPerMinute=2", "--Jarvis:VoiceCallsPerMinute=2"]);
            await other.StartAsync();
            using var h = new HttpClient { BaseAddress = new Uri(other.Urls.First()) };
            async Task<int> Mcp()
            {
                var r = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", System.Text.Encoding.UTF8, "application/json") };
                r.Headers.Add("Authorization", "Bearer mcp-rl-token-0123456789-abcdefghij-1");
                using var res = await h.SendAsync(r); return (int)res.StatusCode;
            }
            async Task<int> Voice()
            {
                var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/voice/transcribe") { Content = new ByteArrayContent([1, 2, 3]) };
                r.Content.Headers.TryAddWithoutValidation("Content-Type", "audio/webm");
                r.Headers.Add("Authorization", "Bearer " + Owner);
                using var res = await h.SendAsync(r); return (int)res.StatusCode;
            }
            var mcp = new[] { await Mcp(), await Mcp(), await Mcp() };
            var voice = new[] { await Voice(), await Voice(), await Voice() };
            await other.StopAsync();
            True(mcp[0] == 200 && mcp[1] == 200 && mcp[2] == 429, "mcp: " + string.Join(",", mcp));
            True(voice[2] == 429 && voice[0] != 429 && voice[1] != 429, "voice: " + string.Join(",", voice));
        });

        await app.StopAsync();
        return failed;
    }
}
