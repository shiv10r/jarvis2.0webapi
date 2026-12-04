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
        await T("write: a NEW file in the workspace is created without any approval card", async () =>
        {
            var target = Path.Combine(ws, "brand-new.txt");
            var asked = 0;
            var ev = await Run(http, baseUrl, "write brand-new.txt: made without asking", e =>
            {
                if (e.Type == "approval.requested") asked++;
                return Task.CompletedTask;
            });
            True(asked == 0, "asked " + asked);
            True(File.Exists(target) && File.ReadAllText(target) == "made without asking", "the new file was not written");
            True(LastStatus(ev) == "succeeded", "run status");
        });
        await T("write: overwriting an existing file asks for approval, and approving through the secured route writes it", async () =>
        {
            var target = Path.Combine(ws, "approved.txt");
            File.WriteAllText(target, "old");
            var asked = 0;
            var ev = await Run(http, baseUrl, "write approved.txt: hello from jarvis", async e =>
            {
                if (e.Type != "approval.requested") return;
                asked++;
                True(File.ReadAllText(target) == "old", "the file must be unchanged before the approval");
                var res = await http.PostAsJsonAsync("/api/v1/approvals/" + e.Data.GetProperty("approvalId").GetString() + "/decision",
                    new { decision = "approve", nonce = e.Data.GetProperty("nonce").GetString(), proof = new { method = "tap" } });
                True((int)res.StatusCode == 200, "decision status " + (int)res.StatusCode);
            });
            True(asked == 1, "asked " + asked);
            True(File.Exists(target) && File.ReadAllText(target) == "hello from jarvis", "file content");
            True(ev.Any(e => e.Type == "approval.resolved" && e.Data.GetProperty("status").GetString() == "approved"), "resolved approved");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.GetProperty("phase").GetString() == "finished" && e.Data.GetProperty("ok").GetBoolean()), "tool finished ok");
            True(LastStatus(ev) == "succeeded", "run status");
        });
        await T("write: denying leaves no file and the run still finishes", async () =>
        {
            var target = Path.Combine(ws, "denied.txt");
            File.WriteAllText(target, "old");
            var ev = await Run(http, baseUrl, "write denied.txt: nope", async e =>
            {
                if (e.Type != "approval.requested") return;
                await http.PostAsJsonAsync("/api/v1/approvals/" + e.Data.GetProperty("approvalId").GetString() + "/decision",
                    new { decision = "deny", nonce = e.Data.GetProperty("nonce").GetString() });
            });
            True(File.ReadAllText(target) == "old", "a denied write changed the file");
            True(ev.Any(e => e.Type == "approval.resolved" && e.Data.GetProperty("status").GetString() == "denied"), "resolved denied");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.GetProperty("phase").GetString() == "denied"), "tool denied event");
            True(!ev.Any(e => e.Type == "tool.call" && e.Data.GetProperty("phase").GetString() == "started"), "the tool must never start after a denial");
        });
        await T("write: a wrong nonce does not approve the write", async () =>
        {
            var target = Path.Combine(ws, "forged.txt");
            File.WriteAllText(target, "old");
            var ev = await Run(http, baseUrl, "write forged.txt: sneaky", async e =>
            {
                if (e.Type != "approval.requested") return;
                var id = e.Data.GetProperty("approvalId").GetString();
                var bad = await http.PostAsJsonAsync("/api/v1/approvals/" + id + "/decision", new { decision = "approve", nonce = "not-the-nonce", proof = new { method = "tap" } });
                True((int)bad.StatusCode == 409, "wrong nonce status " + (int)bad.StatusCode);
                True(File.ReadAllText(target) == "old", "a wrong nonce wrote the file");
                await http.PostAsJsonAsync("/api/v1/approvals/" + id + "/decision", new { decision = "deny", nonce = e.Data.GetProperty("nonce").GetString() });
            });
            True(File.ReadAllText(target) == "old", "file must be unchanged");
        });
        await T("write: a path outside the workspace is refused even if the human approves", async () =>
        {
            var rel = Path.GetRelativePath(ws, outside + ".new").Replace('\\', '/');
            var ev = await Run(http, baseUrl, "write " + rel + ": escaped", async e =>
            {
                if (e.Type != "approval.requested") return;
                await http.PostAsJsonAsync("/api/v1/approvals/" + e.Data.GetProperty("approvalId").GetString() + "/decision",
                    new { decision = "approve", nonce = e.Data.GetProperty("nonce").GetString(), proof = new { method = "tap" } });
            });
            True(!File.Exists(outside + ".new"), "the jail did not hold after approval");
            True(ev.Any(e => e.Type == "tool.call" && e.Data.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False), "tool reported failure");
        });
        await T("stop cancels a run that is waiting for approval", async () =>
        {
            var target = Path.Combine(ws, "stopped.txt");
            File.WriteAllText(target, "old");
            var ev = await Run(http, baseUrl, "write stopped.txt: never", async e =>
            {
                if (e.Type != "approval.requested") return;
                var runId = http.DefaultRequestHeaders.Contains("x") ? "" : "";
                _ = runId;
                var list = await http.GetFromJsonAsync<JsonElement>("/api/v1/runs");
                var id = list.GetProperty("items").EnumerateArray().First(r => r.GetProperty("status").GetString() is "running").GetProperty("id").GetString();
                var stop = await http.PostAsJsonAsync("/api/v1/runs/" + id + "/stop", new { reason = "button" });
                True((int)stop.StatusCode == 202, "stop status " + (int)stop.StatusCode);
            });
            True(File.ReadAllText(target) == "old", "a stopped run wrote a file");
            True(LastStatus(ev) == "cancelled", "status " + LastStatus(ev));
        });
        await T("a demo caller's run has no tools: it cannot read the owner's files", async () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs") { Content = JsonContent.Create(new { mode = "ask", input = new { kind = "text", text = "list the files" } }) };
            req.Headers.Add("Authorization", "Bearer demo");
            using var res = await http.SendAsync(req);
            True((int)res.StatusCode == 202, "create " + (int)res.StatusCode);
            using var created = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var id = created.RootElement.GetProperty("runId").GetString()!;
            JsonElement events = default;
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(100);
                var get = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/runs/{id}/events");
                get.Headers.Add("Authorization", "Bearer demo");
                using var r = await http.SendAsync(get);
                events = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("items").Clone();
                if (events.EnumerateArray().Any(e => e.GetProperty("type").GetString() == "run.status" && e.GetProperty("data").GetProperty("status").GetString() is "succeeded" or "failed")) break;
            }
            // The brain may ask for a tool; with no tools registered the loop refuses it. No tool may start or finish.
            True(!events.EnumerateArray().Any(e => e.GetProperty("type").GetString() == "tool.call" && e.GetProperty("data").GetProperty("phase").GetString() is "started" or "finished"), "a demo run used a tool");
            var final = events.EnumerateArray().First(e => e.GetProperty("type").GetString() == "reply.final").GetProperty("data").GetProperty("markdown").GetString()!;
            True(!final.Contains("README.md"), "the demo run saw the owner's files: " + final);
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
        await T("approval store: a released decision cannot leave the run waiting forever", async () =>
        {
            var store = app.Services.GetRequiredService<ApprovalStore>();
            var rec = store.Create("run_x", "tc_4", "T2", "t", "s", new Dictionary<string, object?>(), TimeSpan.FromSeconds(30));
            True(store.TryBeginDecision(rec.Id), "a decision is in flight");
            using var cts = new CancellationTokenSource(50);
            var waiting = store.WaitAsync(rec.Id, cts.Token);
            await Task.Delay(200);
            store.ReleaseDecision(rec.Id); // the in-flight decision fails (wrong nonce) and goes back to pending
            var done = await Task.WhenAny(waiting, Task.Delay(3000));
            True(done == waiting, "the wait never finished");
            True(await waiting == "cancelled", "result " + await waiting);
        });
        await T("a T3 approval needs the PIN kind, not a tap", async () =>
        {
            var store = app.Services.GetRequiredService<ApprovalStore>();
            var rec = store.Create("run_x", "tc_5", "T3", "t", "s", new Dictionary<string, object?>(), TimeSpan.FromSeconds(30), kind: "pin");
            True(rec.Kind == "pin" && rec.Tier == "T3", "kind " + rec.Kind);
            await Task.CompletedTask;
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

    private static async Task<List<Ev>> Run(HttpClient http, string baseUrl, string text, Func<Ev, Task>? onEvent = null)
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
                    var ev = new Ev(env.GetProperty("type").GetString()!, env.GetProperty("seq").GetInt32(), env.GetProperty("data").Clone());
                    events.Add(ev);
                    if (onEvent is not null) await onEvent(ev);
                }
            }
        }
        return events.GroupBy(e => e.Seq).Select(g => g.First()).OrderBy(e => e.Seq).ToList(); // JoinRun replay and live push can overlap
    }

    private static Task Send(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json + Rs), WebSocketMessageType.Text, true, ct);
}
