using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Jarvis.Providers.Mock;

/// <summary>
/// Offline provider that replays recorded fixtures. Opens no socket and uses no HTTP types.
/// Kinds: json, text (20-char deltas), tool_calls, error. costUsd is always 0.
/// </summary>
public sealed class MockProvider(MockFixtureStore store, string name = "mock") : ILlmProvider
{
    public const int DeltaSize = 20;

    public string Name => name;

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(
        ProviderRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var response = store.Find(request);
        var kind = response.GetProperty("kind").GetString();
        var usage = ReadUsage(response, request);

        switch (kind)
        {
            case "json":
                yield return new ProviderChunk(ChunkKind.Json, Text: response.GetProperty("json").GetRawText());
                break;
            case "text":
                var text = response.GetProperty("text").GetString() ?? "";
                for (var i = 0; i < text.Length; i += DeltaSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return new ProviderChunk(ChunkKind.TextDelta, Text: text.Substring(i, Math.Min(DeltaSize, text.Length - i)));
                }
                break;
            case "tool_calls":
                var calls = response.GetProperty("toolCalls").EnumerateArray()
                    .Select(c => new ToolCall(c.GetProperty("name").GetString()!, c.GetProperty("args").Clone()))
                    .ToList();
                yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: calls);
                break;
            case "error":
                var code = response.TryGetProperty("code", out var c2) ? c2.GetString() : ErrorCodes.ProviderUnavailable;
                if (code == ErrorCodes.InvalidJson)
                {
                    // Not a failover case: hand back malformed JSON so the caller's validate-and-repair path runs.
                    yield return new ProviderChunk(ChunkKind.Json, Text: "{\"broken\": ");
                    break;
                }
                throw new ProviderException(code ?? ErrorCodes.ProviderUnavailable, $"mock error: {code}");
            default:
                throw new ProviderException(ErrorCodes.MockFixtureMissing, $"unknown fixture kind '{kind}'", failover: false);
        }
        yield return new ProviderChunk(ChunkKind.Done, Usage: usage);
        await Task.CompletedTask;
    }

    private UsageRecord ReadUsage(JsonElement response, ProviderRequest request)
    {
        int Get(JsonElement u, string key) =>
            u.ValueKind == JsonValueKind.Object && u.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : 0;
        response.TryGetProperty("usage", out var usage);
        return new UsageRecord(name, request.Model ?? "mock", request.PromptId,
            Get(usage, "inputTokens"), Get(usage, "outputTokens"), 0m,
            Get(usage, "latencyMs"), Get(usage, "firstTokenMs"), Failover: false);
    }
}
