using System.Text.Json;

namespace Jarvis.AgentLoop.Helpers;

/// <summary>Checks a JSON value against a small JSON-schema subset and returns readable errors (empty list = valid). Never throws.</summary>
public static class SchemaValidator
{
    private const int MaxDepth = 20;

    public static IReadOnlyList<string> Validate(JsonElement value, JsonElement schema)
    {
        var errors = new List<string>();
        try { Check(value, schema, "$", 0, errors); }
        catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException) { errors.Add("$: invalid schema"); }
        return errors;
    }

    private static void Check(JsonElement v, JsonElement s, string path, int depth, List<string> errors)
    {
        if (depth > MaxDepth) { errors.Add("$: too deep"); return; }
        if (s.ValueKind != JsonValueKind.Object) return;

        if (s.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && !TypeMatches(v, t.GetString()!))
        {
            errors.Add($"{path}: expected {t.GetString()}");
            return;
        }
        if (s.TryGetProperty("enum", out var en) && en.ValueKind == JsonValueKind.Array && !en.EnumerateArray().Any(x => x.GetRawText() == v.GetRawText()))
            errors.Add($"{path}: must be one of the allowed values");

        switch (v.ValueKind)
        {
            case JsonValueKind.String:
                var len = v.GetString()!.Length;
                if (s.TryGetProperty("minLength", out var minL) && len < minL.GetInt32()) errors.Add($"{path}: must be at least {minL.GetInt32()} characters");
                if (s.TryGetProperty("maxLength", out var maxL) && len > maxL.GetInt32()) errors.Add($"{path}: must be at most {maxL.GetInt32()} characters");
                break;
            case JsonValueKind.Number:
                var n = v.GetDouble();
                if (s.TryGetProperty("minimum", out var min) && n < min.GetDouble()) errors.Add($"{path}: must be >= {min.GetRawText()}");
                if (s.TryGetProperty("maximum", out var max) && n > max.GetDouble()) errors.Add($"{path}: must be <= {max.GetRawText()}");
                break;
            case JsonValueKind.Object:
                if (s.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
                    foreach (var r in req.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String && !v.TryGetProperty(r.GetString()!, out _)))
                        errors.Add($"{path}.{r.GetString()}: is required");
                if (s.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                    foreach (var p in props.EnumerateObject().Where(p => v.TryGetProperty(p.Name, out _)))
                        Check(v.GetProperty(p.Name), p.Value, $"{path}.{p.Name}", depth + 1, errors);
                break;
            case JsonValueKind.Array:
                if (s.TryGetProperty("items", out var items))
                {
                    var i = 0;
                    foreach (var el in v.EnumerateArray()) Check(el, items, $"{path}[{i++}]", depth + 1, errors);
                }
                break;
        }
    }

    private static bool TypeMatches(JsonElement v, string type) => type switch
    {
        "object" => v.ValueKind == JsonValueKind.Object,
        "array" => v.ValueKind == JsonValueKind.Array,
        "string" => v.ValueKind == JsonValueKind.String,
        "number" => v.ValueKind == JsonValueKind.Number,
        "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _),
        "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => v.ValueKind == JsonValueKind.Null,
        _ => true,
    };
}
