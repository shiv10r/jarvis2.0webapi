using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.Agent.Policy;

/// <summary>Canonical JSON (sorted keys, no whitespace, normalized numbers) so grants bind to exact args.</summary>
public static class CanonicalJson
{
    public static string Serialize(JsonElement e)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) Write(w, e, 0);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string Sha256Hex(JsonElement e)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(e)))).ToLowerInvariant();

    static void Write(Utf8JsonWriter w, JsonElement e, int depth)
    {
        if (depth > 32) throw new InvalidDataException("too deep");
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var props = e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
                for (var i = 1; i < props.Count; i++)
                    if (props[i].Name == props[i - 1].Name) throw new InvalidDataException("duplicate key");
                w.WriteStartObject();
                foreach (var p in props) { w.WritePropertyName(p.Name); Write(w, p.Value, depth + 1); }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var x in e.EnumerateArray()) Write(w, x, depth + 1);
                w.WriteEndArray();
                break;
            case JsonValueKind.String: w.WriteStringValue(e.GetString()); break;
            case JsonValueKind.Number:
                if (e.TryGetInt64(out var l)) w.WriteNumberValue(l);
                else w.WriteRawValue(e.GetDouble().ToString("R", CultureInfo.InvariantCulture));
                break;
            case JsonValueKind.True: w.WriteBooleanValue(true); break;
            case JsonValueKind.False: w.WriteBooleanValue(false); break;
            default: w.WriteNullValue(); break;
        }
    }
}
