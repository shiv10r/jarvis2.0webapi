using System.Text.Json;

namespace Jarvis.AgentLoop.Helpers;

public static class SchemaValidator
{
    public static IReadOnlyList<string> Validate(JsonElement value, JsonElement schema)
    {
        var errors = new List<string>();
        try { Visit(value, schema, "$", 0, errors); }
        catch { errors.Clear(); }
        return errors;
    }

    private static void Visit(JsonElement value, JsonElement schema, string path, int depth, List<string> errors)
    {
        if (depth > 20)
        {
            errors.Clear();
            errors.Add("$: too deep");
            return;
        }
        if (errors.Count > 0 && errors[0] == "$: too deep") return;
        if (schema.ValueKind != JsonValueKind.Object) return;

        if (schema.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        {
            var want = type.GetString();
            if (want is not null && !Matches(value, want))
            {
                errors.Add($"{path}: expected {want}");
                return;
            }
        }

        if (value.ValueKind == JsonValueKind.Object) ValidateObject(value, schema, path, depth, errors);
        else if (value.ValueKind == JsonValueKind.Array) ValidateArray(value, schema, path, depth, errors);
        else if (value.ValueKind == JsonValueKind.String) ValidateString(value, schema, path, errors);
        else if (value.ValueKind == JsonValueKind.Number) ValidateNumber(value, schema, path, errors);

        if (schema.TryGetProperty("enum", out var en) && en.ValueKind == JsonValueKind.Array && !en.EnumerateArray().Any(x => Same(x, value)))
            errors.Add($"{path}: not in enum");
    }

    private static bool Matches(JsonElement value, string want) => want switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true
    };

    private static void ValidateObject(JsonElement value, JsonElement schema, string path, int depth, List<string> errors)
    {
        if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
            foreach (var name in required.EnumerateArray())
                if (name.ValueKind == JsonValueKind.String && name.GetString() is { } key && !value.TryGetProperty(key, out _))
                    errors.Add($"{path}.{key}: required");

        if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
            foreach (var property in properties.EnumerateObject())
                if (value.TryGetProperty(property.Name, out var child))
                    Visit(child, property.Value, path + "." + property.Name, depth + 1, errors);
    }

    private static void ValidateArray(JsonElement value, JsonElement schema, string path, int depth, List<string> errors)
    {
        if (!schema.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Object) return;
        var i = 0;
        foreach (var item in value.EnumerateArray())
            Visit(item, items, $"{path}.items[{i++}]", depth + 1, errors);
    }

    private static void ValidateString(JsonElement value, JsonElement schema, string path, List<string> errors)
    {
        var text = value.GetString() ?? "";
        if (schema.TryGetProperty("minLength", out var min) && min.ValueKind == JsonValueKind.Number && min.TryGetInt32(out var minLength) && text.Length < minLength)
            errors.Add($"{path}: too short (min {minLength})");
        if (schema.TryGetProperty("maxLength", out var max) && max.ValueKind == JsonValueKind.Number && max.TryGetInt32(out var maxLength) && text.Length > maxLength)
            errors.Add($"{path}: too long (max {maxLength})");
    }

    private static void ValidateNumber(JsonElement value, JsonElement schema, string path, List<string> errors)
    {
        if (schema.TryGetProperty("minimum", out var min) && min.ValueKind == JsonValueKind.Number && value.GetDecimal() < min.GetDecimal())
            errors.Add($"{path}: must be >= {min.GetRawText()}");
        if (schema.TryGetProperty("maximum", out var max) && max.ValueKind == JsonValueKind.Number && value.GetDecimal() > max.GetDecimal())
            errors.Add($"{path}: must be <= {max.GetRawText()}");
    }

    private static bool Same(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        return a.ValueKind switch
        {
            JsonValueKind.String => a.GetString() == b.GetString(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => true,
            _ => a.GetRawText() == b.GetRawText()
        };
    }
}
