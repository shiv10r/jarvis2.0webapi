using System.Text;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>The three read-only tools (tier T0): read a file, list a folder, search text. They never write.</summary>
public static class ReadOnlyTools
{
    public static IReadOnlyList<IAgentTool> Create(Workspace ws) => [new FsRead(ws), new FsList(ws), new FsSearch(ws), new DocsSearchTool(ws)];

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "bin", "obj", "dist", ".cache" };

    private sealed class FsRead(Workspace ws) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.read", "Read a text file inside the workspace (first 64 KB).", """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""");
        public string Tier => "T0";
        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            var full = ws.Resolve(Str(args, "path"), out var why);
            if (full is null) return Task.FromResult(new ToolResult(false, why));
            if (!File.Exists(full)) return Task.FromResult(new ToolResult(false, "not_found"));
            using var fs = File.OpenRead(full);
            var buf = new byte[65536];
            var n = fs.Read(buf, 0, buf.Length);
            if (Array.IndexOf(buf, (byte)0, 0, n) >= 0) return Task.FromResult(new ToolResult(false, "binary_file"));
            return Task.FromResult(new ToolResult(true, Encoding.UTF8.GetString(buf, 0, n) + (fs.Length > n ? "\n[truncated]" : "")));
        }
    }

    private sealed class FsList(Workspace ws) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.list", "List a folder inside the workspace (up to 200 entries; folders end with /).", """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""");
        public string Tier => "T0";
        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            var rel = Str(args, "path");
            var full = rel == "." ? ws.Root : ws.Resolve(rel, out _);
            if (full is null) { ws.Resolve(rel, out var why); return Task.FromResult(new ToolResult(false, why)); }
            if (!Directory.Exists(full)) return Task.FromResult(new ToolResult(false, "not_found: that folder does not exist yet. That is fine: fs.write creates every folder it needs, so write the files now."));
            var names = Directory.EnumerateFileSystemEntries(full)
                .Where(p => Workspace.IsVisibleName(Path.GetFileName(p)))
                .Select(p => Path.GetFileName(p) + (Directory.Exists(p) ? "/" : "")).Order().Take(200);
            return Task.FromResult(new ToolResult(true, string.Join('\n', names)));
        }
    }

    private sealed class FsSearch(Workspace ws) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.search", "Find lines containing text in workspace files (up to 100 matches).", """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}""");
        public string Tier => "T0";
        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            var q = Str(args, "query");
            if (string.IsNullOrEmpty(q) || q.Length > 200) return Task.FromResult(new ToolResult(false, "query_invalid"));
            var hits = new List<string>();
            long scanned = 0; // total bytes looked at: a search is never allowed to read a whole disk
            foreach (var file in Walk(ws.Root, 0))
            {
                ct.ThrowIfCancellationRequested();
                var size = new FileInfo(file).Length;
                if (size > 1_000_000) continue;
                scanned += size;
                if (scanned > MaxSearchBytes) { hits.Add("[search stopped: scan limit reached]"); break; }
                var no = 0;
                foreach (var line in File.ReadLines(file))
                {
                    no++;
                    if (!line.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                    hits.Add($"{Path.GetRelativePath(ws.Root, file).Replace('\\', '/')}:{no}: {(line.Length > 160 ? line[..160] : line)}");
                    if (hits.Count >= 100) return Task.FromResult(new ToolResult(true, string.Join('\n', hits)));
                }
            }
            return Task.FromResult(new ToolResult(true, hits.Count == 0 ? "no matches" : string.Join('\n', hits)));
        }

        private const int MaxDepth = 8;
        private const long MaxSearchBytes = 20_000_000;

        private static IEnumerable<string> Walk(string dir, int depth)
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var name = Path.GetFileName(f);
                if (!Workspace.IsVisibleName(name) || new FileInfo(f).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                yield return f;
            }
            if (depth >= MaxDepth) yield break;
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(d);
                if (!Workspace.IsVisibleName(name) || SkipDirs.Contains(name) || new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                foreach (var f in Walk(d, depth + 1)) yield return f;
            }
        }
    }
}

/// <summary>Default policy until the full policy engine is wired in: T0 runs automatically, T1 and above ask the human, unknown tiers are denied.</summary>
public static class DefaultPolicy
{
    public static PolicyDecision Decide(ToolCall call, IAgentTool tool) => tool.Tier switch
    {
        "T0" => new PolicyDecision(Verdict.Allow, "read only"),
        "T1" or "T2" or "T3" => new PolicyDecision(Verdict.NeedsApproval, $"{tool.Tier} action"),
        _ => new PolicyDecision(Verdict.Deny, "unknown tier"),
    };
}
