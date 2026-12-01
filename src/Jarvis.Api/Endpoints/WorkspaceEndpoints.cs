using System.Text;
using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Services;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// The project view's window into the workspace, read only: GET /api/v1/workspace/files lists it (a tree, at most 400 entries, 6 levels deep) and
/// GET /api/v1/workspace/file?path= returns one text file (at most 200 KB). Both use the same path jail as Jarvis's own tools: no "..", no secret files or folders,
/// no links. Owner only; a demo caller sees nothing.
/// </summary>
public static class WorkspaceEndpoints
{
    private const int MaxEntries = 400;
    private const int MaxDepth = 6;
    private const int MaxFileBytes = 200 * 1024;
    private static readonly string[] SkipFolders = ["node_modules", "bin", "obj", "dist", ".cache", "__pycache__"];

    public static void MapWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/workspace/files", Files);
        app.MapGet("/api/v1/workspace/file", ReadFile);
    }

    private static IResult Files(HttpContext ctx, IConfiguration config, Workspace ws)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "The project view needs the owner token");
        var items = new List<object>();
        Walk(ws.Root, ws.Root, 0, items);
        return Results.Json(new { items, truncated = items.Count >= MaxEntries });
    }

    private static void Walk(string root, string dir, int depth, List<object> items)
    {
        if (depth > MaxDepth || items.Count >= MaxEntries) return;
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir).OrderBy(p => !Directory.Exists(p)).ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var path in entries)
        {
            if (items.Count >= MaxEntries) return;
            var name = Path.GetFileName(path);
            if (!Workspace.IsVisibleName(name) || name.StartsWith('.')) continue;
            var info = new FileInfo(path);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue; // never follow a link
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (Directory.Exists(path))
            {
                if (SkipFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                items.Add(new { path = rel, kind = "dir" });
                Walk(root, path, depth + 1, items);
            }
            else items.Add(new { path = rel, kind = "file", size = info.Length });
        }
    }

    private static async Task<IResult> ReadFile(HttpContext ctx, IConfiguration config, Workspace ws, string? path, CancellationToken ct)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "The project view needs the owner token");
        var full = ws.Resolve(path, out _);
        if (full is null || !File.Exists(full) || new FileInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint)) return Problems.Make(ctx, 404, "not_found", "File not found");

        await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[MaxFileBytes + 1];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct)) > 0) read += n;
        var truncated = read > MaxFileBytes;
        var length = Math.Min(read, MaxFileBytes);
        if (Array.IndexOf(buffer, (byte)0, 0, length) >= 0) return Results.Json(new { path = Path.GetRelativePath(ws.Root, full).Replace('\\', '/'), binary = true });
        return Results.Json(new { path = Path.GetRelativePath(ws.Root, full).Replace('\\', '/'), text = Encoding.UTF8.GetString(buffer, 0, length), truncated, binary = false });
    }
}
