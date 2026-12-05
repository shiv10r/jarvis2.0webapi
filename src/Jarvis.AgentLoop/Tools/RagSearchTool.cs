using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Retrieval;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// docs.search backed by the local retrieval service (hybrid search with citations). It keeps the same name and tier as the built-in tool.
/// Workspace text is only ever sent to a service on this computer, read with the same rules as the other read tools (no secret or hidden
/// files, no links). If the service cannot be reached, the built-in keyword search answers instead.
/// </summary>
public sealed class RagSearchTool : IAgentTool
{
    private readonly Workspace _ws;
    private readonly Uri _base;
    private readonly string _token;
    private readonly HttpClient _http;
    private readonly string _project;
    private readonly DocsSearchTool _fallback;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    private RagSearchTool(Workspace ws, Uri baseUrl, string token, HttpClient http)
    {
        (_ws, _base, _token, _http) = (ws, baseUrl, token, http);
        _fallback = new DocsSearchTool(ws);
        _project = "ws-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ws.Root.ToUpperInvariant())))[..16];
    }

    /// <summary>Null unless the address is plain http on this computer and a token is given.</summary>
    public static RagSearchTool? TryCreate(Workspace ws, string? url, string? token, HttpClient http) =>
        !string.IsNullOrWhiteSpace(token) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "http" && u.Host is "127.0.0.1" or "localhost"
            ? new RagSearchTool(ws, u, token, http) : null;

    public ToolSpec Spec => _fallback.Spec;
    public string Tier => "T0";

    public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
    {
        var q = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("query", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (string.IsNullOrWhiteSpace(q) || q.Length > 300) return new ToolResult(false, "query_invalid");
        try
        {
            await SyncAsync(ct);
            using var response = await SendAsync(HttpMethod.Post, $"projects/{_project}/search", new { query = q, limit = 5, mode = "rerank" }, ct);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return new ToolResult(true, Format(doc.RootElement));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            return await _fallback.RunAsync(args, ct);
        }
    }

    /// <summary>Sends files that are new or changed since the service last saw them and removes the ones that are gone.</summary>
    private async Task SyncAsync(CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(_base + _project, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            using var listed = await SendAsync(HttpMethod.Get, $"projects/{_project}/sources", null, ct);
            using var doc = JsonDocument.Parse(await listed.Content.ReadAsStringAsync(ct));
            var there = doc.RootElement.GetProperty("sources").EnumerateArray().Select(s => s.GetString()!).ToHashSet(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (path, text) in WorkspaceCorpus.Files(_ws, ct))
            {
                // The version is part of the name, so "is it there already" also answers "is it unchanged".
                var name = path + "@" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
                seen.Add(name);
                if (!there.Contains(name))
                    (await SendAsync(HttpMethod.Put, $"projects/{_project}/sources/{Uri.EscapeDataString(name)}",
                        new { text, strategy = StrategyFor(path) }, ct)).Dispose();
            }
            foreach (var old in there.Where(s => !seen.Contains(s)))
                (await SendAsync(HttpMethod.Delete, $"projects/{_project}/sources/{Uri.EscapeDataString(old)}", null, ct)).Dispose();
        }
        finally { gate.Release(); }
    }

    private static readonly HashSet<string> CodeFiles = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".ts", ".tsx", ".js", ".mjs", ".py" };

    /// <summary>Documents split by headings, code by function or class, everything else by paragraphs.</summary>
    private static string StrategyFor(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? "markdown" : CodeFiles.Contains(Path.GetExtension(path)) ? "code" : "recursive";

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(_base, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var response = await _http.SendAsync(request, ct);
        return response.EnsureSuccessStatusCode();
    }

    private static string Format(JsonElement root)
    {
        var results = root.GetProperty("results").EnumerateArray().ToList();
        if (!root.GetProperty("answerable").GetBoolean() || results.Count == 0)
            return "The documents do not answer this. Say that you do not know; do not guess.";
        var sb = new StringBuilder();
        for (var i = 0; i < results.Count; i++)
        {
            var source = results[i].GetProperty("source").GetString()!;
            var at = source.LastIndexOf('@');
            var heading = results[i].GetProperty("heading").GetString();
            var text = results[i].GetProperty("text").GetString()!;
            sb.Append('[').Append(i + 1).Append("] ").Append(at > 0 ? source[..at] : source);
            if (!string.IsNullOrEmpty(heading)) sb.Append(" (").Append(heading).Append(')');
            sb.Append('\n').Append(text.Length > 600 ? text[..600] + "..." : text).Append("\n\n");
        }
        return sb.ToString().TrimEnd();
    }
}
