using System.Text.Json;
using System.Text.Json.Nodes;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

/// <summary>
/// What is NOT written to the on-disk archive. A finished run's files keep the conversation (the user's text and Jarvis's reply) and the
/// step list, but not the two places where file contents leak: the full write arguments in an approval preview, and the first 200
/// characters of a tool's output. History is therefore useful on disk without becoming a copy of the workspace.
/// </summary>
public static class RunArchiveRedaction
{
    public static EventEnvelope Redact(EventEnvelope e)
    {
        string? drop = e.Type switch { "approval.requested" => "preview", "tool.call" => "resultSummary", _ => null };
        if (drop is null) return e;
        try
        {
            if (JsonNode.Parse(e.Data.GetRawText()) is not JsonObject obj || !obj.ContainsKey(drop)) return e;
            obj[drop] = drop == "preview" ? new JsonObject() : null;
            return e with { Data = JsonSerializer.SerializeToElement(obj) };
        }
        catch (JsonException) { return e; }
    }
}
