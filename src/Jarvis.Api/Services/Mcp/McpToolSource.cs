using System.Text.Json;
using System.Text.RegularExpressions;
using Jarvis.AgentLoop;
using Jarvis.Providers;

namespace Jarvis.Api.Services.Mcp;

/// <summary>One outside tool exposed to the agent. It is always tier T2: an outside server's tool can have side effects and its output is untrusted, so every call asks the human first.</summary>
public sealed class McpRemoteTool(McpClient client, string remoteName, ToolSpec spec) : IAgentTool
{
    public ToolSpec Spec { get; } = spec;
    public string Tier => "T2";

    public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
    {
        try
        {
            var (isError, text) = await client.CallToolAsync(remoteName, args, ct);
            return new ToolResult(!isError, text);
        }
        catch (McpException e) { return new ToolResult(false, e.Message); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException) { return new ToolResult(false, "the MCP server sent something unexpected"); }
    }
}

/// <summary>
/// Outside MCP servers come ONLY from the owner's configuration (Jarvis:McpServers). Nothing is trusted by default: with no list there are no outside tools.
/// A server must use https (plain http only for localhost), its tools are namespaced mcp.&lt;server&gt;.&lt;tool&gt;, a tool with an odd name or an
/// oversized schema is skipped, and a server that fails is skipped without stopping the run. The tool list is cached for a minute.
/// </summary>
public sealed partial class McpToolSource(IConfiguration config, HttpClient http, Func<DateTimeOffset>? clock = null)
{
    public const int MaxToolsPerServer = 20, MaxSchemaChars = 8_000;
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<IAgentTool> _cached = [];
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;

    // \z (not $): in .NET, $ also matches before a final newline, so "read\n" would pass a $-anchored check.
    [GeneratedRegex(@"^[a-z0-9-]{1,20}\z")] private static partial Regex ServerName();
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,40}\z")] private static partial Regex ToolName();
    // A token setting must be named MCP_...: a typo or copy-paste can never send GROQ_API_KEY or the owner token to a third-party server.
    [GeneratedRegex(@"^MCP_[A-Z0-9_]{1,40}\z")] private static partial Regex TokenSetting();
    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,40}\z")] private static partial Regex Identifier();

    private static readonly HashSet<string> SchemaKeys = new(StringComparer.Ordinal)
        { "type", "properties", "required", "items", "enum", "minimum", "maximum", "minLength", "maxLength" };

    /// <summary>
    /// An outside server's schema reaches the model's tool list, so only its structure is kept: free text (titles, descriptions, examples,
    /// defaults) is dropped, because it could carry instructions. Property names are kept only if they are plain identifiers.
    /// </summary>
    public static string StructuralSchema(string schemaJson)
    {
        using var doc = JsonDocument.Parse(schemaJson);
        // The root of a tool's input schema must be an object schema; anything else (a string, an array) would make the model provider
        // reject the whole tool list. Whatever the server sent, the root we hand on is always {"type":"object", ...}.
        if (doc.RootElement.ValueKind != JsonValueKind.Object || Clean(doc.RootElement, 0) is not System.Text.Json.Nodes.JsonObject root) return "{\"type\":\"object\"}";
        root["type"] = "object";
        return root.ToJsonString();
    }

    private static System.Text.Json.Nodes.JsonNode? Clean(JsonElement e, int depth)
    {
        if (depth > 6) return null;
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var o = new System.Text.Json.Nodes.JsonObject();
                foreach (var p in e.EnumerateObject())
                {
                    if (p.NameEquals("properties") && p.Value.ValueKind == JsonValueKind.Object)
                    {
                        var props = new System.Text.Json.Nodes.JsonObject();
                        foreach (var q in p.Value.EnumerateObject().Take(40))
                            if (System.Text.RegularExpressions.Regex.IsMatch(q.Name, @"^[A-Za-z_][A-Za-z0-9_]{0,40}\z") && Clean(q.Value, depth + 1) is { } c) props[q.Name] = c;
                        o["properties"] = props;
                    }
                    else if (SchemaKeys.Contains(p.Name) && Clean(p.Value, depth + 1) is { } v) o[p.Name] = v;
                }
                // Keep the result valid after filtering: an enum that lost every value is dropped, and "required" may only name properties that survived.
                if (o["enum"] is System.Text.Json.Nodes.JsonArray en && en.Count == 0) o.Remove("enum");
                if (o["required"] is System.Text.Json.Nodes.JsonArray req)
                {
                    var kept = new System.Text.Json.Nodes.JsonArray();
                    foreach (var r in req) if (r is not null && o["properties"] is System.Text.Json.Nodes.JsonObject pr && pr.ContainsKey(r.GetValue<string>())) kept.Add(r.GetValue<string>());
                    if (kept.Count > 0) o["required"] = kept; else o.Remove("required");
                }
                return o;
            case JsonValueKind.Array:
                var a = new System.Text.Json.Nodes.JsonArray();
                foreach (var x in e.EnumerateArray().Take(40))
                    if (x.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Object)
                        if (Clean(x, depth + 1) is { } c) a.Add(c);
                return a;
            // Only identifier-like strings survive (type names, required property names, enum values): no spaces, so no sentences and no instructions.
            case JsonValueKind.String: return e.GetString() is { } s && Identifier().IsMatch(s) ? s : null;
            case JsonValueKind.Number: return System.Text.Json.Nodes.JsonNode.Parse(e.GetRawText());
            case JsonValueKind.True or JsonValueKind.False: return e.GetBoolean();
            default: return null;
        }
    }

    public static bool IsAllowedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && string.IsNullOrEmpty(u.UserInfo) &&
        (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    public async Task<IReadOnlyList<IAgentTool>> GetToolsAsync(CancellationToken ct)
    {
        var servers = config.GetSection("Jarvis:McpServers").GetChildren().ToList();
        if (servers.Count == 0) return [];
        await _gate.WaitAsync(ct);
        try
        {
            if (_now() - _loadedAt < CacheFor) return _cached;
            var tools = new List<IAgentTool>();
            foreach (var s in servers)
            {
                var name = s["Name"];
                if (name is null || !ServerName().IsMatch(name) || !IsAllowedUrl(s["Url"])) continue;
                var tokenVar = s["TokenVar"]; // the NAME of the setting that holds the token; the value is read at call time and never stored
                if (!string.IsNullOrEmpty(tokenVar) && !TokenSetting().IsMatch(tokenVar)) continue; // only MCP_... names: never another secret by mistake
                var client = new McpClient(http, new Uri(s["Url"]!), () => string.IsNullOrEmpty(tokenVar) ? null : config[tokenVar]);
                try
                {
                    foreach (var t in (await client.ListToolsAsync(ct)).Take(MaxToolsPerServer))
                    {
                        if (!ToolName().IsMatch(t.Name) || t.SchemaJson.Length > MaxSchemaChars) continue;
                        var description = "(outside tool from " + name + ") " + (t.Description.Length > 300 ? t.Description[..300] : t.Description);
                        tools.Add(new McpRemoteTool(client, t.Name, new ToolSpec($"mcp.{name}.{t.Name}", description, StructuralSchema(t.SchemaJson))));
                    }
                }
                catch (Exception e) when (e is McpException or JsonException or InvalidOperationException or FormatException or ArgumentException)
                { /* this server is skipped (it failed or sent something odd); the run goes on without its tools */ }
            }
            _cached = tools;
            _loadedAt = _now();
            return _cached;
        }
        finally { _gate.Release(); }
    }
}
