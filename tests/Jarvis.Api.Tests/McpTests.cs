using System.Text;
using System.Text.Json;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>The MCP server: protocol basics, read-only tools only, owner token required.</summary>
internal static class McpTests
{
    private const string Owner = "owner-secret-mcp-63e8";
    private const string Demo = "demo-token-mcp-1a77";

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS mcp: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL mcp: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var ws = Path.Combine(AppContext.BaseDirectory, "mcp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        File.WriteAllText(Path.Combine(ws, "notes.md"), "The deployment checklist: run the tests, then ask the owner.");
        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", $"--Jarvis:WorkspaceRoot={ws}"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        async Task<(int Status, JsonElement Body)> Post(string json, string? token = Owner)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (token is not null) req.Headers.Add("Authorization", "Bearer " + token);
            using var res = await http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            return ((int)res.StatusCode, text.Length > 0 && text.TrimStart().StartsWith('{') ? JsonDocument.Parse(text).RootElement.Clone() : default);
        }

        await T("initialize answers with the protocol version and the tools capability", async () =>
        {
            var (s, b) = await Post("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""");
            True(s == 200 && b.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString() == "jarvis", "initialize failed");
            True(b.GetProperty("result").GetProperty("capabilities").TryGetProperty("tools", out _), "tools capability missing");
            True(b.GetProperty("id").GetInt32() == 1, "id not echoed");
        });

        await T("a notification gets 202 and no body", async () =>
        {
            var (s, _) = await Post("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            True(s == 202, "status " + s);
        });

        await T("tools/list offers the read-only tools and never a write tool", async () =>
        {
            var (_, b) = await Post("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            var names = b.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToList();
            True(names.Contains("fs.read") && names.Contains("fs.list") && names.Contains("docs.search"), "missing tools: " + string.Join(",", names));
            True(!names.Any(n => n.Contains("write") || n.Contains("delete")), "a write tool is exposed: " + string.Join(",", names));
        });

        await T("tools/call runs a read tool and returns text content", async () =>
        {
            var (_, b) = await Post("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"docs.search","arguments":{"query":"deployment checklist"}}}""");
            var r = b.GetProperty("result");
            True(!r.GetProperty("isError").GetBoolean(), "tool reported an error");
            True(r.GetProperty("content")[0].GetProperty("text").GetString()!.Contains("notes.md:1-1"), "no citation in " + r.GetRawText());
        });

        await T("a tool error is returned as isError, and the jail still holds", async () =>
        {
            var (_, b) = await Post("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"fs.read","arguments":{"path":"../secret.txt"}}}""");
            True(b.GetProperty("result").GetProperty("isError").GetBoolean(), "an escape was not refused");
        });

        await T("fs.write is not reachable through MCP", async () =>
        {
            var (_, b) = await Post("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"fs.write","arguments":{"path":"x.txt","content":"hi"}}}""");
            True(b.GetProperty("error").GetProperty("code").GetInt32() == -32602, "write tool accepted: " + b.GetRawText());
            True(!File.Exists(Path.Combine(ws, "x.txt")), "a file was written");
        });

        await T("bad input gets the standard JSON-RPC errors", async () =>
        {
            True((await Post("{ not json")).Body.GetProperty("error").GetProperty("code").GetInt32() == -32700, "parse error code");
            True((await Post("""{"jsonrpc":"2.0","id":6,"method":"nope"}""")).Body.GetProperty("error").GetProperty("code").GetInt32() == -32601, "method not found code");
            True((await Post("""{"jsonrpc":"2.0","id":7}""")).Body.GetProperty("error").GetProperty("code").GetInt32() == -32600, "invalid request code");
        });

        await T("no token is 401 and the demo token is 403", async () =>
        {
            True((await Post("""{"jsonrpc":"2.0","id":8,"method":"ping"}""", null)).Status == 401, "anonymous call allowed");
            True((await Post("""{"jsonrpc":"2.0","id":9,"method":"ping"}""", Demo)).Status == 403, "demo caller allowed");
        });

        await T("an oversized request is refused", async () =>
        {
            var (_, b) = await Post("{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"ping\",\"pad\":\"" + new string('x', 70_000) + "\"}");
            True(b.GetProperty("error").GetProperty("code").GetInt32() == -32600, "big body accepted");
        });

        await app.StopAsync();
        return failed;
    }
}
