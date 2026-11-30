using System.Text;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>The MCP server: protocol basics, read-only tools only, owner token required.</summary>
internal static class McpTests
{
    private const string Owner = "owner-secret-mcp-63e8";
    private const string McpToken = "mcp-only-token-0123456789-abcdef-77aa";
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
        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:DemoToken={Demo}", $"--Jarvis:McpToken={McpToken}", $"--Jarvis:WorkspaceRoot={ws}"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        async Task<(int Status, JsonElement Body)> Post(string json, string? token = McpToken)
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

        await T("only the MCP token works: no token, the owner token and the demo token are all refused (a leaked MCP client config is read-only)", async () =>
        {
            True((await Post("""{"jsonrpc":"2.0","id":8,"method":"ping"}""", null)).Status == 401, "anonymous call allowed");
            True((await Post("""{"jsonrpc":"2.0","id":9,"method":"ping"}""", Owner)).Status == 401, "the owner token opened MCP");
            True((await Post("""{"jsonrpc":"2.0","id":9,"method":"ping"}""", Demo)).Status == 401, "the demo token opened MCP");
            True((await Post("""{"jsonrpc":"2.0","id":9,"method":"ping"}""", McpToken)).Status == 200, "the MCP token was refused");
        });

        await T("without a configured MCP token MCP is off, with a clear 403", async () =>
        {
            var off = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--Jarvis:WorkspaceRoot={ws}"]);
            await off.StartAsync();
            using var h = new HttpClient { BaseAddress = new Uri(off.Urls.First()) };
            var req = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "application/json") };
            req.Headers.Add("Authorization", "Bearer " + Owner);
            using var res = await h.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            await off.StopAsync();
            True((int)res.StatusCode == 403 && text.Contains("mcp_disabled"), $"{(int)res.StatusCode} {text}");
        });

        await T("a weak MCP token (short, or equal to the owner or demo token) switches MCP off instead of weakening it", async () =>
        {
            const string AliasOwner = "owner-token-from-the-alias-setting-0123456789";
            foreach (var weak in new[] { "short-token", Owner, Demo, AliasOwner })
            {
                // The owner token may also be supplied as JARVIS_OWNER_TOKEN; reusing it as the MCP token must be refused too.
                var cfg = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", $"--Jarvis:OwnerToken={Owner}", $"--JARVIS_OWNER_TOKEN={AliasOwner}", $"--Jarvis:DemoToken={Demo}", $"--Jarvis:McpToken={weak}", $"--Jarvis:WorkspaceRoot={ws}"]);
                await cfg.StartAsync();
                using var h = new HttpClient { BaseAddress = new Uri(cfg.Urls.First()) };
                var req = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "application/json") };
                req.Headers.Add("Authorization", "Bearer " + weak);
                using var res = await h.SendAsync(req);
                await cfg.StopAsync();
                True((int)res.StatusCode == 403, $"token '{weak}' opened MCP ({(int)res.StatusCode})");
            }
        });

        await T("every tools/call is audited with the tool name and outcome, never the arguments or the output", async () =>
        {
            var audit = app.Services.GetRequiredService<Jarvis.Api.Services.AuditStore>();
            var before = audit.List(null, "tool_call").Count(a => a.Actor.Kind == "mcp_client");
            await Post("""{"jsonrpc":"2.0","id":20,"method":"tools/call","params":{"name":"docs.search","arguments":{"query":"deployment checklist SECRETWORD"}}}""");
            var entries = audit.List(null, "tool_call").Where(a => a.Actor.Kind == "mcp_client").ToList();
            True(entries.Count == before + 1, "no audit entry was written");
            var last = entries[^1];
            True(last.Tool == "docs.search" && last.Tier == "T0" && last.Summary.Contains("ok"), "entry: " + last.Summary);
            True(!last.Summary.Contains("SECRETWORD") && !last.Summary.Contains("deployment checklist"), "arguments were audited");
        });

        await T("a call to an unknown tool is audited as a denial, but the client's text is never stored", async () =>
        {
            var audit = app.Services.GetRequiredService<Jarvis.Api.Services.AuditStore>();
            var hugeName = "evil-tool-" + new string('x', 5000) + "-MARKER";
            await Post("{\"jsonrpc\":\"2.0\",\"id\":40,\"method\":\"tools/call\",\"params\":{\"name\":\"" + hugeName + "\",\"arguments\":{}}}");
            var denied = audit.List(null, "tool_call").Where(a => a.Actor.Kind == "mcp_client" && a.Decision == "deny").ToList();
            True(denied.Count >= 1, "the denied call was not audited");
            True(denied.All(a => !a.Summary.Contains("MARKER") && !a.Summary.Contains("evil-tool") && a.Summary.Length < 80 && a.Tool == "unknown"), "client text reached the audit log: " + denied[^1].Summary.Length + " chars");
        });

        await T("odd JSON-RPC shapes get a protocol error, never a 500", async () =>
        {
            True((await Post("""{"jsonrpc":"2.0","id":30,"method":5}""")).Body.GetProperty("error").GetProperty("code").GetInt32() == -32600, "numeric method");
            True((await Post("""{"jsonrpc":"2.0","id":31,"method":{"a":1}}""")).Body.GetProperty("error").GetProperty("code").GetInt32() == -32600, "object method");
            var bad = await Post("""{"jsonrpc":"2.0","id":32,"method":"tools/call","params":{"name":{"x":1}}}""");
            True(bad.Status == 200 && bad.Body.GetProperty("error").GetProperty("code").GetInt32() == -32602, "object tool name: " + bad.Status);
            var args = await Post("""{"jsonrpc":"2.0","id":33,"method":"tools/call","params":{"name":"fs.read","arguments":"not an object"}}""");
            True(args.Status == 200, "string arguments gave " + args.Status);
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
