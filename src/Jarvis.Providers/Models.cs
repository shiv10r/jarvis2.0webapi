using System.Text.Json;

namespace Jarvis.Providers;

// Adapted from v1 ILlmProvider: generalized from one interview request shape to messages + tools.
public sealed record ChatMessage(string Role, string Content);

public sealed record ToolSpec(string Name, string Description, string ParametersSchemaJson);

public sealed record ToolCall(string Name, JsonElement Args);

public sealed record ProviderRequest(
    string PromptId,
    IReadOnlyList<ChatMessage> Messages,
    IReadOnlyList<ToolSpec>? Tools = null,
    string? Model = null,
    double? Temperature = null);

/// <summary>Shape of the agent-events.md "usage" event data (minus runId/seq/ts).</summary>
public sealed record UsageRecord(
    string Provider,
    string Model,
    string PromptId,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    int LatencyMs,
    int FirstTokenMs,
    bool Failover);

public enum ChunkKind { TextDelta, Json, ToolCalls, Done }

/// <summary>One streamed piece. Json carries raw text so the caller schema-validates it like live output.</summary>
public sealed record ProviderChunk(
    ChunkKind Kind,
    string? Text = null,
    IReadOnlyList<ToolCall>? ToolCalls = null,
    UsageRecord? Usage = null);

public static class ErrorCodes
{
    public const string ProviderUnavailable = "provider_unavailable";
    public const string Timeout = "timeout";
    public const string InvalidJson = "invalid_json";
    public const string MockFixtureMissing = "mock_fixture_missing";
}

/// <param name="code">Stable error code.</param>
/// <param name="message">Human-readable message.</param>
/// <param name="failover">True when the router should try the next provider.</param>
public sealed class ProviderException(string code, string message, bool failover = true) : Exception(message)
{
    public string Code { get; } = code;
    public bool Failover { get; } = failover;
}

public interface ILlmProvider
{
    string Name { get; }
    IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest request, CancellationToken cancellationToken);
}
