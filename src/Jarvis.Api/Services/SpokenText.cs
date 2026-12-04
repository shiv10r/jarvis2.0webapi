using System.Text.RegularExpressions;

namespace Jarvis.Api.Services;

/// <summary>
/// The text Jarvis reads aloud, made from the on-screen answer. Code blocks, tables and long lists are never read out loud: they are replaced by a short
/// pointer to the screen, and a long answer is cut at a sentence so the voice stays short and human.
/// </summary>
public static partial class SpokenText
{
    public const int MaxChars = 420;

    [GeneratedRegex(@"```[\s\S]*?(```|$)", RegexOptions.NonBacktracking)] private static partial Regex Fence();
    [GeneratedRegex(@"^\s*\|.*\|\s*$", RegexOptions.Multiline | RegexOptions.NonBacktracking)] private static partial Regex TableRow();
    [GeneratedRegex(@"^\s*([-*+]|\d+[.)])\s+.*$", RegexOptions.Multiline | RegexOptions.NonBacktracking)] private static partial Regex ListItem();
    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.NonBacktracking)] private static partial Regex Link();
    [GeneratedRegex(@"[`*_#>\[\]|]", RegexOptions.NonBacktracking)] private static partial Regex Markup();
    [GeneratedRegex(@"\s+", RegexOptions.NonBacktracking)] private static partial Regex Spaces();

    public static string For(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var hadCode = Fence().IsMatch(markdown);
        var text = Fence().Replace(markdown, " ");
        var hadStructure = TableRow().IsMatch(text) || ListItem().Matches(text).Count > 3;
        text = TableRow().Replace(text, " ");
        if (ListItem().Matches(text).Count > 3) text = ListItem().Replace(text, " ");
        text = Link().Replace(text, "$1");
        text = Spaces().Replace(Markup().Replace(text, ""), " ").Trim();

        var cut = false;
        if (text.Length > MaxChars)
        {
            var end = text.LastIndexOfAny(['.', '!', '?'], MaxChars - 1);
            text = end >= MaxChars / 3 ? text[..(end + 1)] : text[..MaxChars].TrimEnd() + "…";
            cut = true;
        }
        if (hadCode || hadStructure || cut) text = (text + " The details are on the screen.").Trim();
        return text;
    }
}
