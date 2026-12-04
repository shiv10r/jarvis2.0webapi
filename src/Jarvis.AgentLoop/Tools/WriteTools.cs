using System.Text;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// fs.write (tier T2): create or replace a text file inside the workspace. The policy makes every T2 call wait for a human approval,
/// so this tool only ever runs after a tap. It still enforces the same jail as the read tools, because the approval shows what the model asked for,
/// not what the path resolves to.
/// </summary>
public static class WriteTools
{
    public const int MaxBytes = 100_000;

    public static IReadOnlyList<IAgentTool> Create(Workspace ws) => [new FsWrite(ws)];

    /// <summary>
    /// A known way generated apps break, caught at the moment of writing so the model fixes the file in the same turn. A style written as a string inside a script template
    /// (style="color: red") crashes React with error 62 and the whole page stays blank; it must be an object (style=${{ color: 'red' }}) or a CSS class.
    /// </summary>
    public static string Advice(string path, string content)
    {
        var ext = Path.GetExtension(path);
        if (!(ext.Equals(".js", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mjs", StringComparison.OrdinalIgnoreCase))) return "";
        return System.Text.RegularExpressions.Regex.IsMatch(content, "\\bstyle\\s*=\\s*[\"'][^\"'$]*[:;][^\"']*[\"']", System.Text.RegularExpressions.RegexOptions.NonBacktracking)
            ? "\nWARNING: this script writes style as a text string (style=\"...\"). React crashes on that and the page stays blank. Rewrite the file now with style=${{ ... }} objects or CSS classes in a <style> block, and keep everything else."
            : "";
    }

    private sealed class FsWrite(Workspace ws) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("fs.write", "Create or replace a text file inside the workspace (max 100 KB). Needs the user's approval.",
            """{"type":"object","properties":{"path":{"type":"string"},"content":{"type":"string"}},"required":["path","content"]}""");
        public string Tier => "T2";

        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            var path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            var content = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            if (content is null) return Task.FromResult(new ToolResult(false, "content_required"));
            var bytes = Encoding.UTF8.GetBytes(content);
            if (bytes.Length > MaxBytes) return Task.FromResult(new ToolResult(false, "too_large"));

            var full = ws.Resolve(path, out var why);
            if (full is null) return Task.FromResult(new ToolResult(false, why));
            if (Directory.Exists(full)) return Task.FromResult(new ToolResult(false, "is_a_directory"));

            var dir = Path.GetDirectoryName(full)!;
            if (!ws.IsInside(dir)) return Task.FromResult(new ToolResult(false, "path_escape"));
            Directory.CreateDirectory(dir);
            // Re-check after creating folders: the parent must still resolve inside the root and must not be a link.
            if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint) || !ws.IsInside(Path.GetFullPath(dir)))
                return Task.FromResult(new ToolResult(false, "path_link"));

            var temp = Path.Combine(dir, ".jarvis-" + Guid.NewGuid().ToString("N")[..8] + ".tmp");
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, full, overwrite: true); // replace in one step: a failure never leaves a half-written target
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            var shown = Path.GetRelativePath(ws.Root, full).Replace('\\', '/');
            return Task.FromResult(new ToolResult(true, $"wrote {bytes.Length} bytes to {shown}" + Advice(shown, content)));
        }
    }
}
