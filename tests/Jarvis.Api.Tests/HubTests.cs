using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Jarvis.Api.Tests;

/// <summary>Speaks the SignalR JSON protocol over a raw WebSocket (no client package needed).</summary>
internal static class HubTests
{
    private const char Rs = '\u001e';

    public static async Task JoinRunReplaysAndStreams(HttpClient http, string baseUrl)
    {
        var runId = await RunTests.Create(http);
        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await ws.ConnectAsync(new Uri(baseUrl.Replace("http", "ws") + "/hubs/agent"), cts.Token);
        await Send(ws, "{\"protocol\":\"json\",\"version\":1}", cts.Token);
        await Send(ws, "{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}", cts.Token);

        var seqs = new SortedSet<int>();
        var completed = false;
        var buffer = new StringBuilder();
        var chunk = new byte[8192];
        while (!(completed && seqs.Contains(5)))
        {
            var r = await ws.ReceiveAsync(chunk, cts.Token);
            buffer.Append(Encoding.UTF8.GetString(chunk, 0, r.Count));
            var text = buffer.ToString();
            var parts = text.Split(Rs);
            buffer.Clear().Append(parts[^1]);
            foreach (var m in parts[..^1].Where(p => p.Length > 0))
            {
                using var doc = JsonDocument.Parse(m);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetInt32() : 0;
                if (type == 1 && root.GetProperty("target").GetString() == "event")
                {
                    var env = root.GetProperty("arguments")[0];
                    Check.Equal("run.status", env.GetProperty("type").GetString(), "event type");
                    Check.Equal(runId, env.GetProperty("runId").GetString(), "runId");
                    seqs.Add(env.GetProperty("seq").GetInt32());
                }
                else if (type == 3)
                {
                    completed = true;
                    Check.True(root.GetProperty("result").GetProperty("joined").GetBoolean(), "joined");
                }
            }
        }
        Check.True(seqs.SequenceEqual([1, 2, 3, 4, 5]), "seqs 1..5 got " + string.Join(",", seqs));
    }

    private static Task Send(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json + Rs), WebSocketMessageType.Text, true, ct);
}
