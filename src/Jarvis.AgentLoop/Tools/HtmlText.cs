using System.Net;
using System.Text.RegularExpressions;

namespace Jarvis.AgentLoop.Tools;

/// <summary>Turns a web page into plain readable text: no scripts, no styles, no markup, no links to follow. The result is data for the model, never instructions.</summary>
public static partial class HtmlText
{
    // The safe regex engine has no back-references, so each block type gets its own pattern.
    private static readonly Regex[] Blocks = new[] { "script", "style", "noscript", "svg", "head", "nav", "footer", "form", "iframe", "template" }
        .Select(tag => new Regex($@"<{tag}\b[\s\S]*?</{tag}\s*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)).ToArray();
    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.NonBacktracking)] private static partial Regex Comments();
    [GeneratedRegex(@"</?(p|div|br|li|h[1-6]|tr|section|article|header|blockquote)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)] private static partial Regex Breaks();
    [GeneratedRegex(@"<[^>]*>", RegexOptions.NonBacktracking)] private static partial Regex Tags();
    [GeneratedRegex(@"[ \t\r\f\v]+", RegexOptions.NonBacktracking)] private static partial Regex Spaces();
    [GeneratedRegex(@"\n\s*\n+", RegexOptions.NonBacktracking)] private static partial Regex Blank();
    [GeneratedRegex(@"<title[^>]*>([\s\S]*?)</title>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)] private static partial Regex TitleRx();

    public static (string Title, string Text) Extract(string html, int maxChars)
    {
        if (string.IsNullOrEmpty(html)) return ("", "");
        var title = TitleRx().Match(html) is { Success: true } m ? Clean(WebUtility.HtmlDecode(Tags().Replace(m.Groups[1].Value, ""))) : "";
        var t = Comments().Replace(html, " ");
        foreach (var rx in Blocks) t = rx.Replace(t, " ");
        t = Breaks().Replace(t, "\n");
        t = Tags().Replace(t, " ");
        t = WebUtility.HtmlDecode(t);
        t = new string(t.Where(c => !char.IsControl(c) || c == '\n').ToArray());
        t = Spaces().Replace(t, " ");
        t = string.Join('\n', t.Split('\n').Select(l => l.Trim()));
        t = Blank().Replace(t, "\n\n").Trim();
        return (title, t.Length > maxChars ? t[..maxChars] + "\n[cut]" : t);
    }

    private static string Clean(string s) => Spaces().Replace(new string(s.Where(c => !char.IsControl(c)).ToArray()), " ").Trim();
}
