using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

/// <summary>End-to-end tests of the real run: HTTP create, live hub events, the agent loop with the real read-only tools. No model key, no network.</summary>
internal static class AgentRunTests
{
    private const char Rs = '\u001e';

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS agent-run: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL agent-run: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var ws = Path.Combine(Path.GetTempPath(), "jarvis-api-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(ws, "src"));
        File.WriteAllText(Path.Combine(ws, "README.md"), "# Demo project\nThe TODO list is short.\n");
        File.WriteAllText(Path.Combine(ws, ".env"), "API_KEY=topsecretvalue");
        var outside = Path.Combine(Path.GetTempPath(), "jarvis-outside-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(outside, "OUTSIDE-DATA");

        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={ws}"]);
        await app.StartAsync();
        var baseUrl = app.Urls.First();
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        await T("list files: tool events, reply names the files, run succeeds", async () =>
        {
            var ev = await Run(http, baseUrl, "list the files");
            True(Types(ev).Contains("tool.call"), "tool.call");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.GetProperty("phase").GetString() == "started"), "started");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.GetProperty("phase").GetString() == "finished" && e.Data.GetProperty("ok").GetBoolean()), "finished ok");
            var final = ev.Single(e => e.Type == "reply.final").Data.GetProperty("markdown").GetString()!;
            True(final.Contains("README.md") && final.Contains("src/"), final);
            True(!final.Contains(".env"), "secret file name must not be listed");
            True(LastStatus(ev) == "succeeded", "status " + LastStatus(ev));
        });
        await T("read a file returns its content", async () =>
        {
            var ev = await Run(http, baseUrl, "read README.md");
            True(ev.Single(e => e.Type == "reply.final").Data.GetProperty("markdown").GetString()!.Contains("Demo project"), "content");
        });
        await T("search finds a line", async () =>
        {
            var ev = await Run(http, baseUrl, "search for TODO");
            True(ev.Single(e => e.Type == "reply.final").Data.GetProperty("markdown").GetString()!.Contains("README.md:2"), "match");
        });
        await T("a secret file is never returned", async () =>
        {
            var ev = await Run(http, baseUrl, "read .env");
            True(!JsonSerializer.Serialize(ev.Select(e => e.Data.ToString())).Contains("topsecretvalue"), "secret leaked");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False), "tool reported failure");
        });
        await T("a path outside the workspace is never returned", async () =>
        {
            var rel = Path.GetRelativePath(ws, outside).Replace('\\', '/');
            var ev = await Run(http, baseUrl, "read " + rel);
            True(!string.Join(" ", ev.Select(e => e.Data.ToString())).Contains("OUTSIDE-DATA"), "outside data leaked");
        });
        await T("an unsupported request gets the offline help text", async () =>
        {
            var ev = await Run(http, baseUrl, "write me a poem");
            True(ev.Single(e => e.Type == "reply.final").Data.GetProperty("markdown").GetString()!.Contains("without a model key"), "help");
        });
        await T("events have strictly increasing seq starting at 1", async () =>
        {
            var ev = await Run(http, baseUrl, "list files");
            True(ev.Select(e => e.Seq).SequenceEqual(Enumerable.Range(1, ev.Count)), "seq " + string.Join(",", ev.Select(e => e.Seq)));
        });
        await T("approval store: Create then Wait is released by the decision, once", async () =>
        {
            var store = app.Services.GetRequiredService<ApprovalStore>();
            var rec = store.Create("run_x", "tc_1", "T2", "Allow x?", "Allow x", new Dictionary<string, object?>(), TimeSpan.FromSeconds(30));
            var waiting = store.WaitAsync(rec.Id, default);
            True(!waiting.IsCompleted, "must wait for a decision");
            True(store.TryBeginDecision(rec.Id), "first decision begins");
            True(!store.TryBeginDecision(rec.Id), "second decision refused");
            store.FinishDecision(rec.Id, "approved");
            True(await waiting == "approved", "wait result");
        });
        await T("approval store: an unanswered approval expires as denied-equivalent", async () =>
        {
            var store = app.Services.GetRequiredService<ApprovalStore>();
            var rec = store.Create("run_x", "tc_2", "T2", "t", "s", new Dictionary<string, object?>(), TimeSpan.FromMilliseconds(150));
            True(await store.WaitAsync(rec.Id, default) == "expired", "expired");
            True(store.Get(rec.Id)!.Status == "expired", "status expired");
            True(!store.TryBeginDecision(rec.Id), "cannot decide after expiry");
        });
        await T("approval store: cancelling the run cancels the approval", async () =>
        {
            var store = app.Services.GetRequiredService<ApprovalStore>();
            var rec = store.Create("run_x", "tc_3", "T2", "t", "s", new Dictionary<string, object?>(), TimeSpan.FromSeconds(30));
            using var cts = new CancellationTokenSource(100);
            True(await store.WaitAsync(rec.Id, cts.Token) == "cancelled", "cancelled");
        });

        await app.StopAsync();
        try { Directory.Delete(ws, true); File.Delete(outside); } catch { }
        return failed;
    }

    private sealed record Ev(string Type, int Seq, JsonElement Data);
    private static List<string> Types(List<Ev> ev) => ev.Select(e => e.Type).ToList();
    private static string LastStatus(List<Ev> ev) => ev.Last(e => e.Type == "run.status").Data.GetProperty("status").GetString()!;

    private static async Task<List<Ev>> Run(HttpClient http, string baseUrl, string text)
    {
        var res = await http.PostAsJsonAsync("/api/v1/runs", new { mode = "ask", input = new { kind = "text", text } });
        if ((int)res.StatusCode != 202) throw new Exception("create failed " + (int)res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var runId = doc.RootElement.GetProperty("runId").GetString()!;

        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await ws.ConnectAsync(new Uri(baseUrl.Replace("http", "ws") + "/hubs/agent"), cts.Token);
        await Send(ws, "{\"protocol\":\"json\",\"version\":1}", cts.Token);
        await Send(ws, "{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}", cts.Token);

        var events = new List<Ev>();
        var buffer = new StringBuilder();
        var bytes = new byte[32768];
        while (!events.Any(e => e.Type == "run.status" && e.Data.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled"))
        {
            var r = await ws.ReceiveAsync(bytes, cts.Token);
            buffer.Append(Encoding.UTF8.GetString(bytes, 0, r.Count));
            var parts = buffer.ToString().Split(Rs);
            buffer.Clear().Append(parts[^1]);
            foreach (var m in parts[..^1].Where(x => x.Length > 0))
            {
                using var md = JsonDocument.Parse(m);
                var root = md.RootElement;
                if (root.TryGetProperty("type", out var t) && t.GetInt32() == 1 && root.GetProperty("target").GetString() == "event")
                {
                    var env = root.GetProperty("arguments")[0];
                    events.Add(new Ev(env.GetProperty("type").GetString()!, env.GetProperty("seq").GetInt32(), env.GetProperty("data").Clone()));
                }
            }
        }
        return events.GroupBy(e => e.Seq).Select(g => g.First()).OrderBy(e => e.Seq).ToList(); // JoinRun replay and live push can overlap
    }

    private static Task Send(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json + Rs), WebSocketMessageType.Text, true, ct);
}
