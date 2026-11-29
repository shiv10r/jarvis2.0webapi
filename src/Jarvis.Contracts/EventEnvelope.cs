using System.Text.Json;

namespace Jarvis.Contracts;

/// <summary>Hub and replay envelope (agent-events.md). Data holds the typed payload as JSON.</summary>
public sealed record EventEnvelope(int V, string Type, string? RunId, int Seq, DateTimeOffset Ts, JsonElement Data)
{
    public static EventEnvelope Create<T>(string type, string? runId, int seq, T data) =>
        new(1, type, runId, seq, DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(data, Json.Options));
}
