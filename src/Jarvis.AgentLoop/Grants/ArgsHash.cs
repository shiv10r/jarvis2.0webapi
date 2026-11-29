using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.AgentLoop.Grants;

/// <summary>SHA-256 of tool arguments in a canonical form (sorted object keys, no whitespace), so a grant binds to exactly these arguments.</summary>
public static class ArgsHash
{
    public static string Of(JsonElement args)
    {
        var sb = new StringBuilder();
        Write(args, sb);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    private static void Write(JsonElement e, StringBuilder sb)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var first = true;
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(JsonSerializer.Serialize(p.Name)).Append(':');
                    Write(p.Value, sb);
                }
                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var i = 0;
                foreach (var item in e.EnumerateArray()) { if (i++ > 0) sb.Append(','); Write(item, sb); }
                sb.Append(']');
                break;
            default:
                sb.Append(e.GetRawText());
                break;
        }
    }
}
