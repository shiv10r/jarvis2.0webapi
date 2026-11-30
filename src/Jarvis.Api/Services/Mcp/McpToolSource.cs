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

    [GeneratedRegex("^[a-z0-9-]{1,20}$")] private static partial Regex ServerName();
    [GeneratedRegex("^[A-Za-z0-9._-]{1,40}$")] private static partial Regex ToolName();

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
                var client = new McpClient(http, new Uri(s["Url"]!), () => string.IsNullOrEmpty(tokenVar) ? null : config[tokenVar]);
                try
                {
                    foreach (var t in (await client.ListToolsAsync(ct)).Take(MaxToolsPerServer))
                    {
                        if (!ToolName().IsMatch(t.Name) || t.SchemaJson.Length > MaxSchemaChars) continue;
                        var description = "(outside tool from " + name + ") " + (t.Description.Length > 300 ? t.Description[..300] : t.Description);
                        tools.Add(new McpRemoteTool(client, t.Name, new ToolSpec($"mcp.{name}.{t.Name}", description, t.SchemaJson)));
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
