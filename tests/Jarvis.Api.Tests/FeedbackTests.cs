using System.Text;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Api.Services;

namespace Jarvis.Api.Tests;

/// <summary>The "did it work?" feedback: stored with secrets removed, only for runs the caller can see, written to feedback.jsonl when a data folder is set.</summary>
internal static class FeedbackTests
{
    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS feedback: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL feedback: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("a pasted key and control characters never reach the stored text, and long notes are cut", async () =>
        {
            var store = new FeedbackStore(null);
            var e = store.Add("run_x", "bad", "it failed, my key gsk_abcdef1234567890xyz was in the log\u0007 password=hunter2hunter2", "Build a dashboard", "failed", null);
            True(e.Note is not null && !e.Note.Contains("gsk_abcdef") && !e.Note.Contains("hunter2") && !e.Note.Contains('\u0007') && e.Note.Contains("[redacted]"), e.Note ?? "null");
            True(FeedbackStore.Clean(new string('x', 900), 500).Length <= 501, "cut to 500");
            True(store.Recent(10).Count == 1, "kept");
            for (var i = 0; i < FeedbackStore.MaxEntries + 20; i++) store.Add("r", "good", null, "t", "succeeded", null);
            True(store.Recent(100).Count == 100 && store.Recent(1000).Count == 100, "list is capped at 100");
            await Task.CompletedTask;
        });

        var dir = Path.Combine(Path.GetTempPath(), "jarvis-feedback-" + Guid.NewGuid().ToString("N")[..8]);
        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:DataDir={dir}"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        try
        {
            async Task<string> NewRun()
            {
                var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs") { Content = new StringContent("{\"mode\":\"ask\",\"input\":{\"kind\":\"text\",\"text\":\"hello\"}}", Encoding.UTF8, "application/json") };
                req.Headers.Add("Idempotency-Key", "fb-" + Guid.NewGuid().ToString("N"));
                using var res = await http.SendAsync(req);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("runId").GetString()!;
            }
            async Task<(int, string)> Fb(string runId, string json)
            {
                using var res = await http.PostAsync($"/api/v1/runs/{runId}/feedback", new StringContent(json, Encoding.UTF8, "application/json"));
                return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
            }

            await T("good and bad ratings are accepted for a real run, anything else is a 400, an unknown run is a 404", async () =>
            {
                var id = await NewRun();
                True((await Fb(id, "{\"rating\":\"bad\",\"note\":\"it did not build the app\"}")).Item1 == 202, "bad accepted");
                True((await Fb(id, "{\"rating\":\"good\"}")).Item1 == 202, "good accepted");
                True((await Fb(id, "{\"rating\":\"meh\"}")).Item1 == 400, "bad rating word");
                True((await Fb(id, "not json")).Item1 == 400, "not json");
                True((await Fb("run_doesnotexist", "{\"rating\":\"good\"}")).Item1 == 404, "unknown run");
            });
            await T("the list returns the latest entries and the file has one JSON line per entry", async () =>
            {
                using var res = await http.GetAsync("/api/v1/feedback?limit=5");
                var body = await res.Content.ReadAsStringAsync();
                True((int)res.StatusCode == 200 && body.Contains("it did not build the app"), body);
                var lines = File.ReadAllLines(Path.Combine(dir, "feedback.jsonl"));
                True(lines.Length >= 2 && lines.All(l => JsonDocument.Parse(l).RootElement.GetProperty("rating").GetString() is "good" or "bad"), "file lines: " + lines.Length);
            });
        }
        finally { await app.StopAsync(); try { Directory.Delete(dir, true); } catch { } }
        return failed;
    }
}
