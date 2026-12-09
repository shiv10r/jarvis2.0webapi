using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Retrieval;

/// <summary>
/// Reads the workspace's text files into chunks for search. It follows the same rules as the other read tools: hidden, secret and
/// credential names are skipped, links are not followed, and there are hard limits on depth, file size, file count and total bytes.
/// </summary>
public static class WorkspaceCorpus
{
    public const int ChunkLines = 30, OverlapLines = 5, MaxDepth = 8, MaxFiles = 2000;
    public const long MaxFileBytes = 500_000, MaxTotalBytes = 5_000_000;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".md", ".txt", ".cs", ".ts", ".tsx", ".js", ".mjs", ".json", ".py", ".yaml", ".yml", ".css", ".html", ".sql", ".csv" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "bin", "obj", "dist", ".cache" };

    public static IReadOnlyList<Chunk> Load(Workspace ws, CancellationToken ct) =>
        Files(ws, ct).SelectMany(f => Split(f.Path, f.Text.Split('\n'))).ToList();

    /// <summary>Every readable text file as (relative path, whole text), within the limits above.</summary>
    public static IEnumerable<(string Path, string Text)> Files(Workspace ws, CancellationToken ct)
    {
        long total = 0;
        var files = 0;
        foreach (var file in Walk(ws.Root, 0))
        {
            ct.ThrowIfCancellationRequested();
            if (!TextExtensions.Contains(Path.GetExtension(file))) continue;
            var size = new FileInfo(file).Length;
            if (size > MaxFileBytes) continue;
            if (++files > MaxFiles || (total += size) > MaxTotalBytes) break;
            string[] lines;
            try { lines = File.ReadAllLines(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (lines.Any(l => l.Contains('\0'))) continue; // binary
            yield return (Path.GetRelativePath(ws.Root, file).Replace('\\', '/'), string.Join('\n', lines));
        }
    }

    /// <summary>Overlapping windows of lines, so a sentence that straddles a boundary still lands whole in one chunk.</summary>
    public static IEnumerable<Chunk> Split(string path, IReadOnlyList<string> lines)
    {
        for (var start = 0; start < lines.Count; start += ChunkLines - OverlapLines)
        {
            var end = Math.Min(lines.Count, start + ChunkLines);
            var text = string.Join('\n', lines.Skip(start).Take(end - start));
            if (!string.IsNullOrWhiteSpace(text)) yield return new Chunk(path, start + 1, end, text);
            if (end >= lines.Count) yield break;
        }
    }

    private static IEnumerable<string> Walk(string dir, int depth)
    {
        foreach (var f in Directory.EnumerateFiles(dir))
            if (Workspace.IsVisibleName(Path.GetFileName(f)) && !new FileInfo(f).Attributes.HasFlag(FileAttributes.ReparsePoint)) yield return f;
        if (depth >= MaxDepth) yield break;
        foreach (var d in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(d);
            if (!Workspace.IsVisibleName(name) || SkipDirs.Contains(name) || new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var f in Walk(d, depth + 1)) yield return f;
        }
    }
}
