using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Api.Services.Mcp;

public sealed class McpException(string message) : Exception(message);

public sealed record RemoteTool(string Name, string Description, string SchemaJson);

/// <summary>
/// A small Model Context Protocol client (JSON-RPC 2.0 over HTTP). It talks to a server the owner listed, never follows redirects, caps the
/// size of every reply, times out, and sends the server's token only in the Authorization header. Messages never contain the token, the URL
/// or the server's reply body: a remote server is untrusted and its words must not end up in logs or errors.
/// </summary>
public sealed class McpClient(HttpClient http, Uri endpoint, Func<string?> token)
{
    public const int MaxResponseBytes = 256 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private bool _initialized;
    private int _id;

    public async Task<IReadOnlyList<RemoteTool>> ListToolsAsync(CancellationToken ct)
    {
        await EnsureInitializedAsync(ct);
        var result = await RpcAsync("tools/list", new JsonObject(), ct);
        var tools = new List<RemoteTool>();
        if (result["tools"] is not JsonArray arr) return tools;
        foreach (var t in arr)
        {
            if (Str(t?["name"]) is not { } name) continue;
            tools.Add(new RemoteTool(name, Str(t?["description"]) ?? "", (t?["inputSchema"] ?? new JsonObject { ["type"] = "object" }).ToJsonString()));
        }
        return tools;
    }

    public async Task<(bool IsError, string Text)> CallToolAsync(string name, JsonElement args, CancellationToken ct)
    {
        await EnsureInitializedAsync(ct);
        var result = await RpcAsync("tools/call", new JsonObject { ["name"] = name, ["arguments"] = JsonNode.Parse(args.GetRawText()) }, ct);
        var text = new StringBuilder();
        if (result["content"] is JsonArray parts)
            foreach (var p in parts) if (Str(p?["type"]) == "text") text.Append(Str(p?["text"])).Append('\n');
        var isError = result["isError"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        return (isError, text.ToString().TrimEnd());
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized) return;
        await RpcAsync("initialize", new JsonObject { ["protocolVersion"] = "2025-03-26", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "jarvis", ["version"] = "0.1.0" } }, ct);
        _initialized = true;
    }

    private async Task<JsonNode> RpcAsync(string method, JsonNode parameters, CancellationToken ct)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref _id), ["method"] = method, ["params"] = parameters };
        using var msg = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (token() is { Length: > 0 } t) msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + t);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        HttpResponseMessage res;
        try { res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new McpException("the MCP server did not answer in time"); }
        catch (HttpRequestException) { throw new McpException("cannot reach the MCP server"); }
        using (res)
        {
            if ((int)res.StatusCode is >= 300 and < 400) throw new McpException("the MCP server tried to redirect; redirects are not followed");
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new McpException("the MCP server refused the token");
            if (!res.IsSuccessStatusCode) throw new McpException($"the MCP server answered {(int)res.StatusCode}");

            using var buffer = new MemoryStream();
            try
            {
                await using var stream = await res.Content.ReadAsStreamAsync(timeout.Token);
                var chunk = new byte[16 * 1024];
                int n;
                while ((n = await stream.ReadAsync(chunk, timeout.Token)) > 0)
                {
                    buffer.Write(chunk, 0, n);
                    if (buffer.Length > MaxResponseBytes) throw new McpException("the MCP server's reply was too large");
                }
            }
            catch (IOException) { throw new McpException("the MCP server dropped the connection"); } // a reset in the middle of the body
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new McpException("the MCP server did not answer in time"); }

            JsonNode? root;
            try { root = JsonNode.Parse(buffer.ToArray()); }
            catch (JsonException) { throw new McpException("the MCP server sent invalid JSON"); }
            // Only an integer error code is shown; anything else the server sent is dropped (it is untrusted text).
            if (root?["error"] is JsonNode err) throw new McpException("the MCP server returned an error (code " + (err["code"] is JsonValue c && c.TryGetValue<int>(out var code) ? code.ToString() : "?") + ")");
            return root?["result"] ?? throw new McpException("the MCP server sent no result");
        }
    }
}
