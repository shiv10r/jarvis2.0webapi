using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Jarvis.MockServer.Tests;

internal static class ScenarioTests
{
    private const char Rs = '\u001e';

    public static async Task<List<JsonElement>> PlayScenario(HttpClient http, string baseUrl, string name,
        string? approve = null, string? deny = null, string? timeoutApproval = null, string? stopAfterType = null)
    {
        var body = await GetRequestBody(name);
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs");
        req.Headers.Add("X-Mock-Scenario", name);
        req.Headers.Add("X-Mock-Speed", "0");
        req.Headers.Add("X-Device-Id", "dev_ph1");
        req.Content = JsonContent.Create(body);
        var res = await http.SendAsync(req);
        Check.Equal(202, (int)res.StatusCode, "create status " + name);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var runId = doc.RootElement.GetProperty("runId").GetString()!;

        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await ws.ConnectAsync(new Uri(baseUrl.Replace("http", "ws") + "/hubs/agent"), cts.Token);
        await Send(ws, "{\"protocol\":\"json\",\"version\":1}", cts.Token);
        await Send(ws, "{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}", cts.Token);

        var events = new List<JsonElement>();
        var buffer = new StringBuilder();
        var bytes = new byte[16384];
        var decided = false;
        var stopped = false;
        while (!IsTerminal(events))
        {
            var r = await ws.ReceiveAsync(bytes, cts.Token);
            buffer.Append(Encoding.UTF8.GetString(bytes, 0, r.Count));
            var textBuf = buffer.ToString();
            var parts = textBuf.Split(Rs);
            buffer.Clear().Append(parts[^1]);
            foreach (var m in parts[..^1].Where(x => x.Length > 0))
            {
                using var md = JsonDocument.Parse(m);
                var root = md.RootElement;
                var msgType = root.TryGetProperty("type", out var t) ? t.GetInt32() : 0;
                if (msgType == 1 && root.GetProperty("target").GetString() == "event")
                {
                    var ev = root.GetProperty("arguments")[0].Clone();
                    events.Add(ev);
                    var evType = ev.GetProperty("type").GetString();
                    if (!decided && evType == "approval.requested")
                    {
                        var id = ev.GetProperty("data").GetProperty("approvalId").GetString();
                        if (timeoutApproval == id) { decided = true; }
                        else if (approve == id)
                        {
                            decided = true;
                            await Send(ws, "{\"type\":1,\"invocationId\":\"2\",\"target\":\"Decide\",\"arguments\":[\"" + id + "\",{\"decision\":\"approve\",\"proof\":{\"method\":\"tap\"}}]}", cts.Token);
                        }
                        else if (deny == id)
                        {
                            decided = true;
                            await Send(ws, "{\"type\":1,\"invocationId\":\"2\",\"target\":\"Decide\",\"arguments\":[\"" + id + "\",{\"decision\":\"deny\",\"proof\":{\"method\":\"tap\"}}]}", cts.Token);
                        }
                    }
                    if (!stopped && stopAfterType is not null && evType == stopAfterType)
                    {
                        stopped = true;
                        await Send(ws, "{\"type\":1,\"invocationId\":\"3\",\"target\":\"Stop\",\"arguments\":[\"" + runId + "\",\"button\"]}", cts.Token);
                    }
                }
            }
        }
        return events;
    }

    public static async Task PlayDeleteReject(HttpClient http, string baseUrl)
    {
        var body = await GetRequestBody("delete-bulk-count");
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs");
        req.Headers.Add("X-Mock-Scenario", "delete-bulk-count");
        req.Headers.Add("X-Mock-Speed", "0");
        req.Content = JsonContent.Create(body);
        var res = await http.SendAsync(req);
        Check.Equal(202, (int)res.StatusCode, "create");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var runId = doc.RootElement.GetProperty("runId").GetString()!;

        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await ws.ConnectAsync(new Uri(baseUrl.Replace("http", "ws") + "/hubs/agent"), cts.Token);
        await Send(ws, "{\"protocol\":\"json\",\"version\":1}", cts.Token);
        await Send(ws, "{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}", cts.Token);

        var events = new List<JsonElement>();
        var buffer = new StringBuilder();
        var bytes = new byte[16384];
        var rejected = false; var approved = false;
        while (!IsTerminal(events))
        {
            var r = await ws.ReceiveAsync(bytes, cts.Token);
            buffer.Append(Encoding.UTF8.GetString(bytes, 0, r.Count));
            var parts = buffer.ToString().Split(Rs);
            buffer.Clear().Append(parts[^1]);
            foreach (var m in parts[..^1].Where(x => x.Length > 0))
            {
                using var md = JsonDocument.Parse(m);
                var root = md.RootElement;
                var msgType = root.TryGetProperty("type", out var t) ? t.GetInt32() : 0;
                if (msgType == 1 && root.GetProperty("target").GetString() == "event")
                {
                    var ev = root.GetProperty("arguments")[0].Clone();
                    events.Add(ev);
                    if (!rejected && ev.GetProperty("type").GetString() == "approval.requested")
                    {
                        var wrong = new { decision = "approve", proof = new { method = "tap", spokenCount = 7 } };
                        var dres = await http.PostAsJsonAsync("/api/v1/approvals/apr_9D/decision", wrong);
                        Check.Equal(422, (int)dres.StatusCode, "wrong count status");
                        using var dd = JsonDocument.Parse(await dres.Content.ReadAsStringAsync());
                        Check.Equal("count_mismatch", dd.RootElement.GetProperty("code").GetString(), "code");
                        rejected = true;
                        var right = new { decision = "approve", proof = new { method = "tap", spokenCount = 42 } };
                        var ok = await http.PostAsJsonAsync("/api/v1/approvals/apr_9D/decision", right);
                        Check.Equal(200, (int)ok.StatusCode, "right count status");
                        approved = true;
                    }
                }
            }
        }
        Check.True(rejected && approved, "reject+approve");
        AssertSeq(events);
        AssertLastStatus(events, "succeeded");
    }

    public static void AssertSeq(List<JsonElement> events)
    {
        for (var i = 0; i < events.Count; i++)
            Check.Equal(i + 1, events[i].GetProperty("seq").GetInt32(), "seq");
    }

    public static void AssertTypes(List<JsonElement> events, params string[] types)
    {
        Check.Equal(types.Length, events.Count, "count");
        for (var i = 0; i < types.Length; i++)
            Check.Equal(types[i], events[i].GetProperty("type").GetString(), "type[" + i + "]");
    }

    public static void AssertContains(List<JsonElement> events, string type, Func<JsonElement, bool> pred)
    {
        Check.True(events.Any(e => e.GetProperty("type").GetString() == type && pred(e)), "contains " + type);
    }

    public static void AssertLastStatus(List<JsonElement> events, string status)
    {
        var last = events.Last(e => e.GetProperty("type").GetString() == "run.status");
        Check.Equal(status, last.GetProperty("data").GetProperty("status").GetString(), "last status");
    }

    private static bool IsTerminal(List<JsonElement> events)
    {
        if (events.Count == 0) return false;
        var last = events[^1];
        if (last.GetProperty("type").GetString() != "run.status") return false;
        var st = last.GetProperty("data").GetProperty("status").GetString();
        return st is "succeeded" or "failed" or "cancelled";
    }

    private static async Task<object> GetRequestBody(string name)
    {
        var dir = FindScenariosDir();
        var json = await File.ReadAllTextAsync(Path.Combine(dir, name + ".json"));
        using var doc = JsonDocument.Parse(json);
        var req = doc.RootElement.GetProperty("request");
        if (req.TryGetProperty("body", out var b)) return JsonSerializer.Deserialize<object>(b.GetRawText())!;
        return new { };
    }

    private static string FindScenariosDir()
    {
        var cur = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && cur is not null; i++, cur = cur.Parent)
        {
            var c = Path.Combine(cur.FullName, "fixtures", "scenarios");
            if (Directory.Exists(c)) return c;
        }
        throw new DirectoryNotFoundException("fixtures/scenarios");
    }

    private static Task Send(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json + Rs), WebSocketMessageType.Text, true, ct);
}
