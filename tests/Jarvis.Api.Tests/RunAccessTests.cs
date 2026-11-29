using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>
/// Security review (D-044): who may read a run's data, join its live stream or stop it, tested on a server configured like a real deployment
/// (a token is required). No run id, however it leaks, lets a stranger read anything.
/// </summary>
internal static class RunAccessTests
{
    private const char Rs = '\u001e';
    private const string Owner = "owner-secret-9a1f3c";
    private const string Demo = "demo-token-77b2";

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS access: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL access: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Driver=stub", "--Jarvis:Environment=production",
            $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", "--Jarvis:TrustedDevices=laptop1:desktop"]);
        await app.StartAsync();
        var baseUrl = app.Urls.First();
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        HttpRequestMessage Req(HttpMethod m, string path, string? token, object? body = null)
        {
            var r = new HttpRequestMessage(m, path);
            if (token is not null) r.Headers.Add("Authorization", "Bearer " + token);
            r.Headers.Add("X-Device-Id", "laptop1");
            if (body is not null) r.Content = JsonContent.Create(body);
            return r;
        }
        async Task<string> StartRun(string token, string text = "hello")
        {
            using var res = await http.SendAsync(Req(HttpMethod.Post, "/api/v1/runs", token, new { mode = "ask", input = new { kind = "text", text } }));
            True((int)res.StatusCode == 202, "create " + (int)res.StatusCode);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("runId").GetString()!;
        }
        async Task<int> Status(HttpMethod m, string path, string? token, object? body = null)
        {
            using var res = await http.SendAsync(Req(m, path, token, body));
            return (int)res.StatusCode;
        }
        // Joins a run on the live connection and returns how many events arrived (0 when refused).
        async Task<int> JoinAndCount(string runId, string? token)
        {
            using var ws = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var url = baseUrl.Replace("http", "ws") + "/hubs/agent" + (token is null ? "" : "?access_token=" + Uri.EscapeDataString(token));
            try { await ws.ConnectAsync(new Uri(url), cts.Token); } catch { return 0; }
            async Task Send(string j) => await ws.SendAsync(Encoding.UTF8.GetBytes(j + Rs), WebSocketMessageType.Text, true, cts.Token);
            try
            {
                await Send("{\"protocol\":\"json\",\"version\":1}");
                await Send("{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}");
            }
            catch { return 0; }
            var count = 0;
            var buf = new byte[16384];
            var text = new StringBuilder();
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buf, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    text.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    var parts = text.ToString().Split(Rs);
                    text.Clear().Append(parts[^1]);
                    foreach (var m in parts[..^1].Where(x => x.Length > 0))
                        if (m.Contains("\"target\":\"event\"")) count++;
                    if (count >= 3) break;
                }
            }
            catch { /* closed or timed out */ }
            return count;
        }

        var runId = await StartRun(Owner);
        await Task.Delay(800); // the stub driver finishes its few status events

        await T("reading a run or its events needs a token", async () =>
        {
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId, null) == 401, "run without token");
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId + "/events", null) == 401, "events without token");
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId + "/events", "wrong-token") == 401, "events with a wrong token");
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId + "/events", Owner) == 200, "events with the owner token");
        });
        await T("a run id alone does not open the live stream", async () =>
        {
            True(await JoinAndCount(runId, null) == 0, "joined without a token");
            True(await JoinAndCount(runId, "wrong-token") == 0, "joined with a wrong token");
            True(await JoinAndCount(runId, Owner) >= 1, "the owner must still be able to join");
        });
        await T("a demo caller cannot read, join, list or stop the owner's runs", async () =>
        {
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId, Demo) == 404, "demo read must look like not found");
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + runId + "/events", Demo) == 404, "demo events");
            True(await JoinAndCount(runId, Demo) == 0, "demo joined the owner's run");
            True(await Status(HttpMethod.Get, "/api/v1/runs", Demo) == 403, "demo list");
            True(await Status(HttpMethod.Post, "/api/v1/runs/" + runId + "/stop", Demo, new { reason = "button" }) == 404, "demo stop");
        });
        await T("a demo caller can see their own run", async () =>
        {
            var own = await StartRun(Demo);
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + own, Demo) == 200, "demo reads own run");
            True(await Status(HttpMethod.Get, "/api/v1/runs/" + own, Owner) == 200, "owner reads any run");
        });
        await T("an unknown run id and a run you may not see answer the same way", async () =>
        {
            using var a = await http.SendAsync(Req(HttpMethod.Get, "/api/v1/runs/run_doesnotexist", Demo));
            using var b = await http.SendAsync(Req(HttpMethod.Get, "/api/v1/runs/" + runId, Demo));
            True((int)a.StatusCode == (int)b.StatusCode, "status differs: probing would work");
        });
        await T("an oversized request text is refused before any parsing", async () =>
        {
            using var res = await http.SendAsync(Req(HttpMethod.Post, "/api/v1/runs", Owner, new { mode = "ask", input = new { kind = "text", text = "search x" + new string(' ', 5000) + "y" } }));
            True((int)res.StatusCode == 400, "status " + (int)res.StatusCode);
            using var ok = await http.SendAsync(Req(HttpMethod.Post, "/api/v1/runs", Owner, new { mode = "ask", input = new { kind = "text", text = new string('a', 4000) } }));
            True((int)ok.StatusCode == 202, "exactly the limit is fine: " + (int)ok.StatusCode);
        });

        await app.StopAsync();
        return failed;
    }
}
