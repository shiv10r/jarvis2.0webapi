using System.Text;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

/// <summary>fs.write and fs.patch (T1). The git snapshot is taken by the API-side orchestration (L3 snapshot work).</summary>
public sealed class FsWriteTools(ToolContext ctx)
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public ToolResult Write(ToolArgs a)
    {
        var (p, fail) = ctx.Guard(a.Str("path", required: true), PathUse.Write);
        if (fail is not null) return fail;
        var content = a.Str("content", ctx.Options.MaxWriteChars, required: true)!;
        var overwrite = a.Bool("overwrite", false);
        if (ctx.Masker.ContainsSecret(content))
            return ToolResult.Fail("blocked.secret_in_content", "Content looks like it contains a secret.");
        if (p!.Relative == ".") return ToolResult.Fail("conflict", "Path is the workspace root.");
        if (Directory.Exists(p.FullPath)) return ToolResult.Fail("conflict", "Path is a folder.");
        var existed = File.Exists(p.FullPath);
        if (existed && !overwrite) return ToolResult.Fail("conflict", "File exists and overwrite is false.");

        Directory.CreateDirectory(Path.GetDirectoryName(p.FullPath)!);
        // Re-check after creating folders: nothing on the way may have become a link.
        var again = ctx.Jail.Resolve(p.Relative);
        if (!again.Ok) return ToolResult.Fail("jail.path", again.Message!);
        var bytes = Utf8.GetBytes(content);
        using (var handle = VerifiedPath.OpenFile(p.FullPath, existed ? FileMode.Open : FileMode.CreateNew,
                   FileAccess.Write, FileShare.None))
        {
            if (handle is null) return ToolResult.Fail("jail.path", "Path changed while the file was being opened.");
            RandomAccess.SetLength(handle, 0);
            RandomAccess.Write(handle, bytes, 0);
        }
        return ToolResult.Success(new() { ["path"] = p.Relative, ["bytesWritten"] = bytes.Length, ["created"] = !existed });
    }

    public ToolResult Patch(ToolArgs a)
    {
        var (p, fail) = ctx.Guard(a.Str("path", required: true), PathUse.Write);
        if (fail is not null) return fail;
        var edits = a.Array("edits", 1, 20);
        if (!File.Exists(p!.FullPath)) return ToolResult.Fail("not_found", "File not found.");
        if (new FileInfo(p.FullPath).Length > ctx.Options.MaxReadBytes) return ToolResult.Fail("too_large", "File is over the limit.");

        using var handle = VerifiedPath.OpenFile(p.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (handle is null) return ToolResult.Fail("jail.path", "Path changed while the file was being opened.");
        var original = new byte[RandomAccess.GetLength(handle)];
        RandomAccess.Read(handle, original, 0);
        var text = Utf8.GetString(original);
        int added = 0, removed = 0, idx = 0;
        foreach (var e in edits)
        {
            var ea = new ToolArgs(e);
            var oldText = ea.Str("oldText", 20000, required: true)!;
            var newText = ea.Str("newText", 20000, def: "")!;
            if (oldText.Length == 0) throw new ToolArgs.Invalid("'oldText' must not be empty.");
            if (ctx.Masker.ContainsSecret(newText))
                return ToolResult.Fail("blocked.secret_in_content", $"Edit {idx} looks like it contains a secret.");
            var first = text.IndexOf(oldText, StringComparison.Ordinal);
            if (first < 0) return ToolResult.Fail("conflict", $"Edit {idx}: oldText not found.");
            if (text.IndexOf(oldText, first + 1, StringComparison.Ordinal) >= 0)
                return ToolResult.Fail("conflict", $"Edit {idx}: oldText matches more than once.");
            text = string.Concat(text.AsSpan(0, first), newText, text.AsSpan(first + oldText.Length));
            removed += oldText.Split('\n').Length; added += newText.Split('\n').Length;
            idx++;
        }
        var updated = Utf8.GetBytes(text);
        RandomAccess.SetLength(handle, updated.Length);
        RandomAccess.Write(handle, updated, 0);
        return ToolResult.Success(new()
        {
            ["path"] = p.Relative, ["editsApplied"] = idx,
            ["diffStat"] = new Dictionary<string, object?> { ["added"] = added, ["removed"] = removed },
        });
    }
}
