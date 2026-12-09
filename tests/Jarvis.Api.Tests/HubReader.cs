using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Jarvis.Api.Tests;

/// <summary>A minimal live-connection client: joins a run and keeps the events in the order the server PUSHED them.</summary>
internal sealed class HubReader : IDisposable
{
    private const char Rs = '\u001e';
    private readonly ClientWebSocket _ws = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(20));
    private readonly StringBuilder _buffer = new();
    public List<(string Type, int Seq, JsonElement Data)> Events { get; } = [];

    public static async Task<HubReader> JoinAsync(Uri api, string runId)
    {
        var r = new HubReader();
        await r._ws.ConnectAsync(new Uri("ws://" + api.Authority + "/hubs/agent"), r._cts.Token);
        await r.SendAsync("{\"protocol\":\"json\",\"version\":1}");
        await r.SendAsync("{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinRun\",\"arguments\":[\"" + runId + "\",0]}");
        return r;
    }

    public async Task UntilAsync(Func<(string Type, int Seq, JsonElement Data), bool> done)
    {
        var bytes = new byte[32768];
        while (!Events.Any(done))
        {
            var received = await _ws.ReceiveAsync(bytes, _cts.Token);
            _buffer.Append(Encoding.UTF8.GetString(bytes, 0, received.Count));
            var parts = _buffer.ToString().Split(Rs);
            _buffer.Clear().Append(parts[^1]);
            foreach (var message in parts[..^1].Where(x => x.Length > 0))
            {
                using var doc = JsonDocument.Parse(message);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var t) || t.GetInt32() != 1 || root.GetProperty("target").GetString() != "event") continue;
                var envelope = root.GetProperty("arguments")[0];
                Events.Add((envelope.GetProperty("type").GetString()!, envelope.GetProperty("seq").GetInt32(), envelope.GetProperty("data").Clone()));
            }
        }
    }

    private Task SendAsync(string json) => _ws.SendAsync(Encoding.UTF8.GetBytes(json + Rs), WebSocketMessageType.Text, true, _cts.Token);

    public void Dispose() { _ws.Dispose(); _cts.Dispose(); }
}
