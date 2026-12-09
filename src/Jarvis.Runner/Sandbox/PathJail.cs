using System.Text.RegularExpressions;

namespace Jarvis.Runner.Sandbox;

public sealed record JailResult(bool Ok, string FullPath, string Relative, string? Message)
{
    public static JailResult Fail(string message) => new(false, "", "", message);
}

/// <summary>
/// Resolves caller paths against one workspace root. Rejects traversal, absolute paths outside
/// the root, drive/ADS/UNC/device syntax, 8.3 short names, and any symlink or junction below the root.
/// </summary>
public sealed partial class PathJail
{
    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
         "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "CONIN$", "CONOUT$"];

    private readonly StringComparison _cmp =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public PathJail(string root) => Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public string Root { get; }

    [GeneratedRegex(@"^[^.]{1,8}~\d+(\..{0,3})?$")]
    private static partial Regex ShortName();

    public JailResult Resolve(string? path)
    {
        var p = string.IsNullOrEmpty(path) ? "." : path;
        if (p.Length > 512) return JailResult.Fail("Path too long.");
        if (p.Any(char.IsControl)) return JailResult.Fail("Path contains control characters.");
        foreach (var rawSeg in p.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (rawSeg != "." && rawSeg != ".." && (rawSeg.EndsWith('.') || rawSeg.EndsWith(' ')))
                return JailResult.Fail("Name ends with dot or space.");
        if (p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal))
            return JailResult.Fail("UNC and device paths are not allowed.");

        string full;
        try
        {
            if (Path.IsPathRooted(p)) full = Path.GetFullPath(p);
            else
            {
                if (p.Contains(':')) return JailResult.Fail("Colon in a relative path is not allowed.");
                full = Path.GetFullPath(Path.Combine(Root, p));
            }
        }
        catch (Exception) { return JailResult.Fail("Invalid path."); }

        full = Path.TrimEndingDirectorySeparator(full);
        if (full.Length > 260) return JailResult.Fail("Path is too long.");
        var inside = full.Equals(Root, _cmp) || full.StartsWith(Root + Path.DirectorySeparatorChar, _cmp);
        if (!inside) return JailResult.Fail("Path leaves the workspace.");

        var rel = full.Length == Root.Length ? "." : full[(Root.Length + 1)..].Replace('\\', '/');
        if (rel == ".") return new JailResult(true, full, ".", null);
        var segs = rel.Split('/');
        foreach (var s in segs)
        {
            if (s.Contains(':')) return JailResult.Fail("Colon (alternate stream) is not allowed.");
            if (s.EndsWith('.') || s.EndsWith(' ')) return JailResult.Fail("Name ends with dot or space.");
            if (ShortName().IsMatch(s)) return JailResult.Fail("Short (8.3) names are not allowed.");
            var stem = s.Split('.')[0].TrimEnd();
            if (Reserved.Any(r => r.Equals(stem, StringComparison.OrdinalIgnoreCase)))
                return JailResult.Fail("Reserved device name.");
        }

        var cur = Root;
        foreach (var s in segs)
        {
            cur = Path.Combine(cur, s);
            if (!Exists(cur)) break;
            if (IsLink(cur)) return JailResult.Fail("Symlink or junction inside the workspace is not followed.");
        }
        return new JailResult(true, full, rel, null);
    }

    private static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    public static bool IsLink(string p)
    {
        try
        {
            var attrs = File.GetAttributes(p);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
            FileSystemInfo info = (attrs & FileAttributes.Directory) != 0 ? new DirectoryInfo(p) : new FileInfo(p);
            return info.LinkTarget is not null || ((attrs & FileAttributes.Directory) == 0 && VerifiedPath.IsHardLinked(p));
        }
        catch (Exception) { return true; }
    }
}
