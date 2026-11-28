using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

/// <summary>
/// fs.delete with the two-phase delete policy: dry run lists, the real call needs confirmCount
/// equal to the dry-run count, and only one real delete per interval. Links are removed, never followed.
/// </summary>
public sealed class FsDeleteTool(ToolContext ctx)
{
    private readonly object _gate = new();
    private DateTimeOffset? _lastDelete;

    private sealed record Item(string Full, string Rel, bool IsDir);

    public ToolResult Delete(ToolArgs a)
    {
        var paths = a.StrList("paths", 1, 200, 512);
        var dry = a.Bool("dryRun", true);
        var confirm = a.OptInt("confirmCount");

        var items = new List<Item>();
        foreach (var raw in paths)
        {
            var (p, fail) = ctx.Guard(raw, PathUse.Delete);
            if (fail is not null) return fail;
            if (p!.Relative == ".") return ToolResult.Fail("blocked.workspace_delete", "The whole workspace cannot be deleted.");
            if (!File.Exists(p.FullPath) && !Directory.Exists(p.FullPath)) return ToolResult.Fail("not_found", $"Not found: {p.Relative}");
            var err = Collect(p.FullPath, p.Relative, items);
            if (err is not null) return err;
        }
        var files = items.Where(i => !i.IsDir).ToList();
        var count = files.Count;
        var data = new Dictionary<string, object?>
        {
            ["dryRun"] = dry, ["count"] = count,
            ["items"] = files.Take(50).Select(i => i.Rel).ToList(),
            ["itemsTruncated"] = count > 50, ["restore"] = "git snapshot",
        };
        if (dry) return ToolResult.Success(data);

        lock (_gate)
        {
            if (confirm != count) return ToolResult.Fail("count_mismatch", $"confirmCount must equal the dry-run count ({count}).");
            var now = ctx.Options.Clock.GetUtcNow();
            if (_lastDelete is { } last && now - last < ctx.Options.DestructiveInterval)
                return ToolResult.Fail("rate.destructive", "One destructive call per 5 minutes.");
            _lastDelete = now;
        }
        // Children first: files, then folders from the deepest up.
        foreach (var i in items.Where(i => !i.IsDir))
            if (TryDelete(i) is { } fail) return fail;
        foreach (var i in items.Where(i => i.IsDir).OrderByDescending(i => i.Full.Length))
            if (TryDelete(i) is { } fail) return fail;
        return ToolResult.Success(data);
    }

    private static ToolResult? TryDelete(Item i)
    {
        try
        {
            if (PathJail.IsLink(i.Full))
            {
                if (i.IsDir) Directory.Delete(i.Full, false); else File.Delete(i.Full);
                return null;
            }
            if (!VerifiedPath.Delete(i.Full, i.IsDir))
                return ToolResult.Fail("jail.path", "Path changed while the file was being deleted.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* leave it, count was confirmed */ }
        return null;
    }

    private static ToolResult? Collect(string full, string rel, List<Item> acc)
    {
        if (PathRules.Classify(rel) == PathClass.Git) return ToolResult.Fail("blocked.git_history", ".git cannot be deleted.");
        if (PathJail.IsLink(full))
        {
            // A link is removed as a file-like item; its target is never touched.
            acc.Add(new Item(full, rel, Directory.Exists(full)));
            return null;
        }
        if (File.Exists(full)) { acc.Add(new Item(full, rel, false)); return null; }
        foreach (var child in new DirectoryInfo(full).EnumerateFileSystemInfos())
        {
            var r = Collect(child.FullName, rel + "/" + child.Name, acc);
            if (r is not null) return r;
        }
        acc.Add(new Item(full, rel, true));
        return null;
    }
}
