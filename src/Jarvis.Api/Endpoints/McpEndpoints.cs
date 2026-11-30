using System.Text.Json;
using System.Text.Json.Nodes;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Services;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// A Model Context Protocol server (JSON-RPC 2.0 over HTTP, POST /mcp) so any MCP client can use Jarvis's tools.
/// Only the read-only tools (tier T0) are offered: nothing that writes is reachable here, because a write needs the human approval
/// flow and an MCP client has no way to answer it. The caller must hold the owner token; demo callers are refused.
/// </summary>
public static class McpEndpoints
{
    private const string ProtocolVersion = "2025-03-26";
    private const int MaxBodyBytes = 64 * 1024;

    public static void MapMcpEndpoints(this IEndpointRouteBuilder app) => app.MapPost("/mcp", Handle);

    private static async Task<IResult> Handle(HttpContext ctx, IConfiguration config, Workspace workspace, RateGate gate, CancellationToken ct)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "MCP needs the owner token");
        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("mcp:" + caller.UserId, config.GetValue("Jarvis:McpCallsPerMinute", 120), TimeSpan.FromMinutes(1), out var wait))
            return Problems.RateLimited(ctx, wait);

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
        if (root is not JsonObject req || req["method"]?.GetValue<string>() is not { } method) return Rpc(null, error: (-32600, "invalid request"));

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
                var name = req["params"]?["name"]?.GetValue<string>();
                var tool = tools.FirstOrDefault(t => t.Spec.Name == name);
                if (tool is null) return Rpc(id, error: (-32602, "unknown tool"));
                using (var argsDoc = JsonDocument.Parse(req["params"]?["arguments"]?.ToJsonString() ?? "{}"))
                {
                    var result = await tool.RunAsync(argsDoc.RootElement.Clone(), ct);
                    return Rpc(id, result: new JsonObject
                    {
                        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Output }),
                        ["isError"] = !result.Ok,
                    });
                }
            default:
                return Rpc(id, error: (-32601, "method not found"));
        }
    }

    private static IResult Rpc(JsonNode? id, JsonNode? result = null, (int Code, string Message)? error = null)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id };
        if (error is { } e) body["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message };
        else body["result"] = result;
        return Results.Content(body.ToJsonString(), "application/json");
    }
}
