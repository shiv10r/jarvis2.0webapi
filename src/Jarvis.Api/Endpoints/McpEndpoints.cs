using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// A Model Context Protocol server (JSON-RPC 2.0 over HTTP, POST /mcp) so any MCP client can use Jarvis's read-only tools.
/// - Only tier T0 tools are offered: a write needs the human approval flow, which an MCP client cannot answer.
/// - It has its OWN token (Jarvis:McpToken). The owner token is never accepted here, so a leaked MCP client config exposes read-only
///   access to the workspace and nothing else. With no McpToken configured, MCP is off (outside the mock environment).
/// - Every tools/call is written to the audit log (tool name and outcome only, never arguments or output).
/// </summary>
public static class McpEndpoints
{
    private const string ProtocolVersion = "2025-03-26";
    private const int MaxBodyBytes = 64 * 1024;
    private const int MinTokenChars = 32;

    public static void MapMcpEndpoints(this IEndpointRouteBuilder app) => app.MapPost("/mcp", Handle);

    private static async Task<IResult> Handle(HttpContext ctx, IConfiguration config, Workspace workspace, RateGate gate, AuditStore audit, CancellationToken ct)
    {
        var mock = (config["Jarvis:Environment"] ?? "mock") == "mock";
        if (mock)
        {
            // The mock environment (tests, fixtures) keeps its permissive caller; a demo caller is still refused.
            var caller = Caller.From(ctx, config);
            if (caller is null) return Problems.Unauthenticated(ctx);
            if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "MCP needs the MCP token");
        }
        else
        {
            var expected = config["Jarvis:McpToken"];
            if (string.IsNullOrEmpty(expected)) return Problems.Forbidden(ctx, "mcp_disabled", "MCP is not enabled", "Set Jarvis:McpToken to turn it on.");
            // The guarantee "a leaked MCP client config is read-only" holds only if the MCP token is its own, long secret.
            // The owner token can come from either setting (Caller.From reads both), so both are compared.
            if (expected.Length < MinTokenChars || expected == config["Jarvis:OwnerToken"] || expected == config["JARVIS_OWNER_TOKEN"] || expected == config["Jarvis:DemoToken"])
                return Problems.Forbidden(ctx, "mcp_disabled", "MCP is not enabled", $"Jarvis:McpToken must be at least {MinTokenChars} characters and different from the owner and demo tokens.");
            if (!SameToken(BearerToken(ctx), expected)) return Problems.Unauthenticated(ctx);
            // Two limits: one global ceiling (there is only one MCP token, so spreading calls over many addresses can never exceed it) and one
            // per client address (so one noisy client cannot use up everyone's share).
            var perMinute = config.GetValue("Jarvis:McpCallsPerMinute", 120);
            if (!gate.TryTake("mcp", perMinute, TimeSpan.FromMinutes(1), out var wait)) return Problems.RateLimited(ctx, wait);
            var rateKey = "mcp:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            if (!gate.TryTake(rateKey, perMinute, TimeSpan.FromMinutes(1), out wait)) return Problems.RateLimited(ctx, wait);
        }

        if (ctx.Request.ContentLength > MaxBodyBytes) return Rpc(null, error: (-32600, "request too large"));
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int n;
        while ((n = await ctx.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBodyBytes) return Rpc(null, error: (-32600, "request too large"));
        }

        JsonNode? root;
        try { root = JsonNode.Parse(buffer.ToArray()); }
        catch (JsonException) { return Rpc(null, error: (-32700, "parse error")); }
        if (root is not JsonObject req || Str(req["method"]) is not { } method) return Rpc(null, error: (-32600, "invalid request"));

        var id = req["id"]?.DeepClone();
        if (id is null) return Results.StatusCode(202); // a notification (for example notifications/initialized) gets no reply

        var tools = ReadOnlyTools.Create(workspace).Where(t => t.Tier == "T0").ToList();
        switch (method)
        {
            case "initialize":
                return Rpc(id, result: new JsonObject
                {
                    ["protocolVersion"] = ProtocolVersion,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "jarvis", ["version"] = "0.1.0" },
                });
            case "ping":
                return Rpc(id, result: new JsonObject());
            case "tools/list":
                var list = new JsonArray();
                foreach (var t in tools)
                    list.Add(new JsonObject { ["name"] = t.Spec.Name, ["description"] = t.Spec.Description, ["inputSchema"] = JsonNode.Parse(t.Spec.ParametersSchemaJson) });
                return Rpc(id, result: new JsonObject { ["tools"] = list });
            case "tools/call":
                var p = req["params"] as JsonObject;
                if (p is null)
                {
                    AuditCall(audit, null, null, "denied", "deny");
                    return Rpc(id, error: (-32602, "invalid params"));
                }
                var name = Str(p["name"]);
                if (name is null)
                {
                    AuditCall(audit, null, null, "denied", "deny");
                    return Rpc(id, error: (-32602, "invalid params"));
                }
                var tool = tools.FirstOrDefault(t => t.Spec.Name == name);
                if (tool is null)
                {
                    AuditCall(audit, null, null, "unknown tool", "deny"); // the client-supplied name is never stored: it is arbitrary text of any size
                    return Rpc(id, error: (-32602, "unknown tool"));
                }
                bool ok;
                string output;
                try
                {
                    using var argsDoc = JsonDocument.Parse(p["arguments"]?.ToJsonString() ?? "{}");
                    var result = await tool.RunAsync(argsDoc.RootElement.Clone(), ct);
                    (ok, output) = (result.Ok, result.Output);
                }
                catch (OperationCanceledException)
                {
                    AuditCall(audit, tool.Spec.Name, tool.Tier, "cancelled", "deny");
                    throw;
                }
                catch (Exception e) { (ok, output) = (false, "error: " + e.GetType().Name); } // only the type, like the agent loop
                AuditCall(audit, tool.Spec.Name, tool.Tier, ok ? "ok" : "failed", "allow");
                return Rpc(id, result: new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = output }),
                    ["isError"] = !ok,
                });
            default:
                return Rpc(id, error: (-32601, "method not found"));
        }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static void AuditCall(AuditStore audit, string? name, string? tier, string outcome, string decision) =>
        audit.Add(AuditStore.Entry("tool_call", new AuditActor("mcp_client", "mcp"), "mcp call " + (name ?? "unknown") + " " + outcome,
            tool: name ?? "unknown", tier: tier, decision: decision));

    private static string BearerToken(HttpContext ctx)
    {
        var h = ctx.Request.Headers.Authorization.ToString();
        return h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : "";
    }

    private static bool SameToken(string given, string expected) =>
        given.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

    private static IResult Rpc(JsonNode? id, JsonNode? result = null, (int Code, string Message)? error = null)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id };
        if (error is { } e) body["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message };
        else body["result"] = result;
        return Results.Content(body.ToJsonString(), "application/json");
    }
}
