using System.Text;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

/// <summary>fs.read and fs.list (T0).</summary>
public sealed class FsReadTools(ToolContext ctx)
{
    private static readonly string[] Ignored = [".git", "node_modules"];

    public ToolResult Read(string callId, ToolArgs a)
    {
        var (p, fail) = ctx.Guard(a.Str("path", required: true), PathUse.Read);
        if (fail is not null) return fail;
        var start = a.Int("startLine", 1, 1, int.MaxValue);
        var max = a.Int("maxLines", 400, 1, 2000);
        using var handle = VerifiedPath.OpenFile(p!.FullPath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (handle is null) return ToolResult.Fail("jail.path", "Path changed while the file was being opened.");
        var len = RandomAccess.GetLength(handle);
        if (len > ctx.Options.MaxReadBytes) return ToolResult.Fail("too_large", "File is over the read limit.");
        var bytes = new byte[(int)len];
        var read = RandomAccess.Read(handle, bytes, 0);

        var lines = Encoding.UTF8.GetString(bytes, 0, read).Split('\n');
        var total = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var slice = lines.Skip(start - 1).Take(max).ToArray();
        var truncated = start - 1 + slice.Length < total;
        var (text, masked) = ctx.Masker.Apply(string.Join('\n', slice));
        return ToolResult.Success(new()
        {
            ["path"] = p.Relative, ["content"] = ToolResult.Wrap(callId, text),
            ["totalLines"] = total, ["encoding"] = "utf-8",
        }, truncated, masked);
    }

    public ToolResult List(ToolArgs a)
    {
        var (p, fail) = ctx.Guard(a.Str("path", def: "."), PathUse.Meta);
        if (fail is not null) return fail;
        var depth = a.Int("depth", 1, 1, 4);
        var glob = a.Str("glob", 100);
        if (!Directory.Exists(p!.FullPath)) return ToolResult.Fail("not_found", "Folder not found.");

        var entries = new List<Dictionary<string, object?>>();
        var truncated = false;
        Walk(p.FullPath, p.Relative == "." ? "" : p.Relative, depth, glob, entries, ref truncated);
        return ToolResult.Success(new() { ["entries"] = entries }, truncated);
    }

    private void Walk(string dir, string rel, int depth, string? glob, List<Dictionary<string, object?>> acc, ref bool truncated)
    {
        foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            if (Ignored.Contains(info.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null) continue;
            var childRel = rel.Length == 0 ? info.Name : rel + "/" + info.Name;
            var isDir = info is DirectoryInfo;
            if (glob is null || GlobMatch(info.Name, glob))
            {
                if (acc.Count >= ctx.Options.MaxListEntries) { truncated = true; return; }
                acc.Add(new()
                {
                    ["path"] = childRel, ["kind"] = isDir ? "dir" : "file",
                    ["bytes"] = isDir ? 0 : ((FileInfo)info).Length,
                    ["modifiedAt"] = info.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                });
            }
            if (isDir && depth > 1)
            {
                Walk(info.FullName, childRel, depth - 1, glob, acc, ref truncated);
                if (truncated) return;
            }
        }
    }

    private static bool GlobMatch(string name, string glob)
    {
        var re = "^" + System.Text.RegularExpressions.Regex.Escape(glob).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(name, re, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
