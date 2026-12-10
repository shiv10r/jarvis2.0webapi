using System.Text.RegularExpressions;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Workflows;

public static partial class WorkspaceChecks
{
    [GeneratedRegex("""^\s*import\s+(?<what>[^'"\n;]*?)\s+from\s+["'](?<path>\.{1,2}/[^"']+)["']""", RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex RelativeImport();

    [GeneratedRegex("""^[A-Za-z_$][\w$]*$""", RegexOptions.NonBacktracking)]
    private static partial Regex PlainName();

    [GeneratedRegex("""^\s*import\s+(?:[^'"\n;]*?\s+from\s+)?["'][^"'\n]+\.css["']""", RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex CssImport();

    /// <summary>
    /// A model writing several small modules often imports a name the other file never exports (or a file that was never written), which shows a blank page.
    /// Only relative imports between the person's own files are checked; names from other places are not looked at.
    /// </summary>

    private static IEnumerable<string> BrokenImports(Workspace ws, string file, string text)
    {
        if (text.Contains("React.", StringComparison.Ordinal) && !text.Contains("import React", StringComparison.Ordinal) && !text.Contains("as React", StringComparison.Ordinal) && !text.Contains("const React", StringComparison.Ordinal) && !text.Contains("let React", StringComparison.Ordinal) && !text.Contains("var React", StringComparison.Ordinal))
            yield return $"{Shown(file)}: it uses React but never imports it. Add: import React from \"https://esm.sh/react@18\"";
        if (CssImport().IsMatch(text))
            yield return $"{Shown(file)}: it imports a CSS file, which a browser cannot do and leaves the page blank. Delete that import line; index.html links the stylesheet";
        var slash = file.Replace('\\', '/').LastIndexOf('/');
        var folder = slash < 0 ? "" : file.Replace('\\', '/')[..(slash + 1)];
        foreach (Match m in RelativeImport().Matches(text).Take(30))
        {
            var target = m.Groups["path"].Value;
            var parts = new List<string>(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
            foreach (var seg in target.Split('/'))
            {
                if (seg == "." || seg.Length == 0) continue;
                if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); } else parts.Add(seg);
            }
            var full = ws.Resolve(string.Join('/', parts), out _);
            if (full is null || !File.Exists(full)) { yield return $"{Shown(file)}: it imports {Shown(target)}, which does not exist{WhereItIs(ws, folder, target)}"; continue; }
            if (new FileInfo(full).Length > MaxFileBytes) continue;
            var other = File.ReadAllText(full);
            var what = m.Groups["what"].Value.Trim();
            var named = what.Contains('{') && what.Contains('}') ? what[(what.IndexOf('{') + 1)..what.LastIndexOf('}')] : "";
            var hasDefault = what.Length > 0 && !what.StartsWith('{') && !what.StartsWith('*');
            if (hasDefault && !other.Contains("export default", StringComparison.Ordinal) && !Regex.IsMatch(other, """export\s*\{[^}]*\bas\s+default\b"""))
                yield return $"{Shown(file)}: it imports the default of {Shown(target)}, which has no export default";
            if (other.Contains("export *", StringComparison.Ordinal) || other.Contains("} from", StringComparison.Ordinal) && other.Contains("export {", StringComparison.Ordinal)) continue; // a file that re-exports from others: its names cannot be checked simply
            foreach (var raw in named.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var name = raw.Split(" as ", StringSplitOptions.TrimEntries)[0];
                if (!PlainName().IsMatch(name)) continue;
                var n = Regex.Escape(name);
                var declared = Regex.IsMatch(other, """export\s+(?:async\s+)?(?:const|let|var|function\*?|class)\s+""" + n + """\b""")
                               || Regex.IsMatch(other, """export\s*\{[^}]*\b""" + n + """\b[^}]*\}""");
                if (!declared) yield return $"{Shown(file)}: it imports {{ {name} }} from {Shown(target)}, which does not export {name}. Change {Shown(target)} to export it, or import what it really exports";
            }
        }
    }

    /// <summary>When a file of that name is somewhere else, say which import path to use: a small model cannot work it out from "does not exist".</summary>
    private static string WhereItIs(Workspace ws, string folder, string target)
    {
        var name = target[(target.LastIndexOf('/') + 1)..];
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
        // Only this app's own folder (its first path segment), and only files Jarvis may show: never a secret, a dot folder or another project.
        var slash = folder.IndexOf('/');
        var start = slash < 0 ? ws.Root : Path.Combine(ws.Root, folder[..slash]);
        if (!Directory.Exists(start)) return "";
        bool Showable(string full)
        {
            var inside = Path.GetRelativePath(ws.Root, full).Replace('\\', '/');
            return ws.Resolve(inside, out _) is not null && inside.Split('/').All(s => !s.StartsWith('.') && s != "node_modules" && Workspace.IsVisibleName(s));
        }
        var found = Directory.EnumerateFiles(start, "*", options).Take(2000).FirstOrDefault(f => Path.GetFileName(f) == name && Showable(f));
        if (found is null) return "";
        var from = folder.Length == 0 ? ws.Root : Path.Combine(ws.Root, folder);
        var relative = Path.GetRelativePath(from, found).Replace('\\', '/');
        return $". That file is there as {Shown(relative.StartsWith("../", StringComparison.Ordinal) ? relative : "./" + relative)}: import that path";
    }
}
