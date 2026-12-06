using System.Text.RegularExpressions;

namespace Jarvis.AgentLoop.Workflows;

public static partial class WorkspaceChecks
{
    [GeneratedRegex("/\\*[\\s\\S]*?(\\*/|$)", RegexOptions.NonBacktracking)] private static partial Regex CssComment();
    [GeneratedRegex("\"(?:[^\"\\\\\\n]|\\\\.)*\"|'(?:[^'\\\\\\n]|\\\\.)*'", RegexOptions.NonBacktracking)] private static partial Regex CssString();

    /// <summary>
    /// A model that runs out of room stops mid-file and still reports success. A whole page that never closes, or a stylesheet with a rule
    /// that never ends, is sent back to it with a plain description. A fragment (no html, body or doctype) is not asked to be a whole page.
    /// </summary>
    private static IEnumerable<string> CutOff(string file, string ext, string text)
    {
        if (ext is ".html" or ".htm")
        {
            var whole = text.Contains("<html", StringComparison.OrdinalIgnoreCase) || text.Contains("<!doctype", StringComparison.OrdinalIgnoreCase) || text.Contains("<body", StringComparison.OrdinalIgnoreCase);
            if (whole && !text.Contains("</html>", StringComparison.OrdinalIgnoreCase))
                yield return $"{Shown(file)}: the page is cut off, it never closes </html>. Write the whole file again, complete, ending with </body></html>";
        }
        else if (ext == ".css")
        {
            var plain = CssString().Replace(CssComment().Replace(text, " "), "\"\"");
            var open = plain.Count(c => c == '{');
            var close = plain.Count(c => c == '}');
            if (open > close) yield return $"{Shown(file)}: the stylesheet is cut off, {open - close} rule(s) are never closed with }}. Write the whole file again, complete";
        }
    }
}
