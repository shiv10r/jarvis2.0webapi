using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.MockServer.Services;

public static class EventTemplate
{
    public static JsonElement Materialize(JsonElement data, string runId, Dictionary<string, string?>? decision)
    {
        var node = JsonNode.Parse(data.GetRawText())!;
        Resolve(node, runId, decision);
        return JsonSerializer.Deserialize<JsonElement>(node.ToJsonString(), JsonOpts.Read);
    }

    private static void Resolve(JsonNode? node, string runId, Dictionary<string, string?>? decision)
    {
        if (node is JsonObject obj)
        {
            foreach (var kv in obj.ToList())
            {
                if (kv.Value is JsonValue val && val.TryGetValue<string>(out var s))
                {
                    obj[kv.Key] = ReplaceToken(s, runId, decision);
                }
                else Resolve(kv.Value, runId, decision);
            }
        }
        else if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
            {
                var item = arr[i];
                if (item is JsonValue val && val.TryGetValue<string>(out var s))
                    arr[i] = ReplaceToken(s, runId, decision);
                else Resolve(item, runId, decision);
            }
        }
    }

    private static JsonValue ReplaceToken(string s, string runId, Dictionary<string, string?>? decision)
    {
        if (s == "$now") return JsonValue.Create(DateTimeOffset.UtcNow.ToString("o"))!;
        if (s.StartsWith("$decision.", StringComparison.Ordinal))
        {
            var key = s["$decision.".Length..];
            if (decision is not null && decision.TryGetValue(key, out var dv)) return JsonValue.Create(dv)!;
            return JsonValue.Create<string?>(null)!;
        }
        if (s.Contains("$runId", StringComparison.Ordinal))
            return JsonValue.Create(s.Replace("$runId", runId))!;
        return JsonValue.Create(s)!;
    }
}
