using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Retrieval;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// docs.search (tier T0, read only): ranks the workspace's text files against a question and returns the best passages, each with a
/// citation (path:first-last line) so an answer can point at its source. Passages are data, never instructions (the loop wraps them).
/// </summary>
public sealed class DocsSearchTool(Workspace ws) : IAgentTool
{
    private const int TopK = 5, SnippetChars = 600;

    public ToolSpec Spec { get; } = new("docs.search",
        "Search the workspace's documents and code for passages that answer a question. Returns the best matches with a citation like path:12-40.",
        """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}""");

    public string Tier => "T0";

    public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
    {
        var q = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("query", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (string.IsNullOrWhiteSpace(q) || q.Length > 300) return Task.FromResult(new ToolResult(false, "query_invalid"));

        var index = new Bm25Index(WorkspaceCorpus.Load(ws, ct));
        var hits = index.Search(q, TopK);
        if (hits.Count == 0) return Task.FromResult(new ToolResult(true, $"no passages matched ({index.Count} chunks searched)"));

        var sb = new StringBuilder();
        for (var i = 0; i < hits.Count; i++)
        {
            var c = hits[i].Chunk;
            var text = c.Text.Length > SnippetChars ? c.Text[..SnippetChars] + "..." : c.Text;
            sb.Append('[').Append(i + 1).Append("] ").Append(c.Path).Append(':').Append(c.StartLine).Append('-').Append(c.EndLine)
              .Append(" (score ").Append(hits[i].Score.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(")\n").Append(text).Append("\n\n");
        }
        return Task.FromResult(new ToolResult(true, sb.ToString().TrimEnd()));
    }
}
