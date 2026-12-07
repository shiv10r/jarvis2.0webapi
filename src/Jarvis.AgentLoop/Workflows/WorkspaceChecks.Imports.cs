using System.Text.RegularExpressions;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Workflows;

public static partial class WorkspaceChecks
{
    [GeneratedRegex("""^\s*import\s+(?<what>[^'"\n;]*?)\s+from\s+["'](?<path>\.{1,2}/[^"']+)["']""", RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex RelativeImport();

    [GeneratedRegex("""^[A-Za-z_$][\w$]*$""", RegexOptions.NonBacktracking)]
    private static partial Regex PlainName();

    /// <summary>
    /// A model writing several small modules often imports a name the other file never exports (or a file that was never written), which shows a blank page.
    /// Only relative imports between the person's own files are checked; names from other places are not looked at.
    /// </summary>

    private static IEnumerable<string> BrokenImports(Workspace ws, string file, string text)
    {
        if (text.Contains("React.", StringComparison.Ordinal) && !text.Contains("import React", StringComparison.Ordinal) && !text.Contains("as React", StringComparison.Ordinal) && !text.Contains("const React", StringComparison.Ordinal) && !text.Contains("let React", StringComparison.Ordinal) && !text.Contains("var React", StringComparison.Ordinal))
            yield return $"{Shown(file)}: it uses React but never imports it. Add: import React from \"https://esm.sh/react@18\"";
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
            if (full is null || !File.Exists(full)) { yield return $"{Shown(file)}: it imports {Shown(target)}, which does not exist"; continue; }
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
}
