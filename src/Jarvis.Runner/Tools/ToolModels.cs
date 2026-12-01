using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.Runner.Tools;

public sealed record ToolCall(string RunId, string CallId, string Tool, JsonElement Args);

public sealed record ToolError(string Code, string Message, bool Retryable = false);

/// <summary>Result envelope from tools.md: ok, data, error, truncated, durationMs, snapshot.</summary>
public sealed record ToolResult(
    bool Ok, Dictionary<string, object?>? Data, ToolError? Error,
    bool Truncated = false, long DurationMs = 0, int SecretsMasked = 0)
{
    public static ToolResult Success(Dictionary<string, object?> data, bool truncated = false, int masked = 0) =>
        new(true, data, null, truncated, 0, masked);

    public static ToolResult Fail(string code, string message, Dictionary<string, object?>? data = null, bool retryable = false) =>
        new(false, data, new ToolError(code, message, retryable));

    public static object Wrap(string callId, string text) =>
        new Dictionary<string, object?> { ["untrusted"] = true, ["source"] = "tool_output:" + callId, ["text"] = text };
}

public sealed record AuditEntry(
    DateTimeOffset At, string RunId, string CallId, string Tool, int Tier, string ArgsSha256,
    bool Ok, string? ErrorCode, long DurationMs);

public interface IAuditSink { void Record(AuditEntry entry); }

public sealed class MemoryAuditSink : IAuditSink
{
    private readonly List<AuditEntry> _entries = [];
    public IReadOnlyList<AuditEntry> Entries { get { lock (_entries) return _entries.ToList(); } }
    public void Record(AuditEntry e) { lock (_entries) _entries.Add(e); }
}

/// <summary>Append-only JSON lines. Holds argument hashes, never argument values.</summary>
public sealed class FileAuditSink(string path) : IAuditSink
{
    private readonly object _gate = new();
    public void Record(AuditEntry e)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        lock (_gate) File.AppendAllText(path, JsonSerializer.Serialize(e) + "\n", Encoding.UTF8);
    }
}

/// <summary>Reads and validates tool arguments. Failures become schema.invalid.</summary>
public sealed class ToolArgs(JsonElement json)
{
    public sealed class Invalid(string message) : Exception(message);

    public static string Hash(JsonElement json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json.ValueKind == JsonValueKind.Undefined ? "" : json.GetRawText()))).ToLowerInvariant();

    private bool TryGet(string name, out JsonElement v)
    {
        v = default;
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out v) && v.ValueKind != JsonValueKind.Null;
    }

    public string? Str(string name, int max = 512, bool required = false, string? def = null)
    {
        if (!TryGet(name, out var v))
            return required ? throw new Invalid($"'{name}' is required.") : def;
        if (v.ValueKind != JsonValueKind.String) throw new Invalid($"'{name}' must be a string.");
        var s = v.GetString()!;
        if (s.Length > max) throw new Invalid($"'{name}' is longer than {max}.");
        return s;
    }

    public int Int(string name, int def, int min, int max)
    {
        if (!TryGet(name, out var v)) return def;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var i)) throw new Invalid($"'{name}' must be an integer.");
        if (i < min || i > max) throw new Invalid($"'{name}' must be {min}..{max}.");
        return i;
    }

    public int? OptInt(string name) => TryGet(name, out var v) && v.TryGetInt32(out var i) ? i : null;

    public bool Bool(string name, bool def) =>
        !TryGet(name, out var v) ? def
        : v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean()
        : throw new Invalid($"'{name}' must be a boolean.");

    public List<string> StrList(string name, int minCount, int maxCount, int maxLen)
    {
        if (!TryGet(name, out var v) || v.ValueKind != JsonValueKind.Array) throw new Invalid($"'{name}' must be an array.");
        var list = v.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new Invalid($"'{name}' items must be strings.")).ToList();
        if (list.Count < minCount || list.Count > maxCount) throw new Invalid($"'{name}' must have {minCount}..{maxCount} items.");
        if (list.Any(s => s.Length > maxLen)) throw new Invalid($"'{name}' item longer than {maxLen}.");
        return list;
    }

    public List<JsonElement> Array(string name, int minCount, int maxCount)
    {
        if (!TryGet(name, out var v) || v.ValueKind != JsonValueKind.Array) throw new Invalid($"'{name}' must be an array.");
        var list = v.EnumerateArray().ToList();
        if (list.Count < minCount || list.Count > maxCount) throw new Invalid($"'{name}' must have {minCount}..{maxCount} items.");
        return list;
    }
}
