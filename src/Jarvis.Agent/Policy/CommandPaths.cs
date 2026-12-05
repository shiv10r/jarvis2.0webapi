using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

/// <summary>
/// Lists everything in a command line that a program could read as a file name, so each one can be checked
/// against the secret path patterns. It over-lists on purpose: shells and git disagree about quotes, escapes,
/// globs and "rev:path", so every reading is tried and one hit is enough.
/// </summary>
static class CommandPaths
{
    // After any of these a path may start: rev:path, --opt=path, @response-file, a,b lists, {a,b}, :(magic)path, :!path.
    static readonly char[] Separators = [':', '=', ',', '{', '}', '(', ')', '@', '!'];
    static readonly Regex Braces = new(@"\{[^{}]*\}", RegexOptions.CultureInvariant);
    static readonly Regex Brackets = new(@"\[[^\]]*\]+", RegexOptions.CultureInvariant);

    public static IEnumerable<string> Candidates(string command)
    {
        var soft = TextNorm.Soft(command);
        var words = new HashSet<string>(ShellWords(soft), StringComparer.Ordinal);
        words.UnionWith(soft.Replace("\"", "").Replace("'", "").Replace("^", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words)
        {
            // A backslash is a path separator on Windows and an escape in sh: try both readings.
            foreach (var reading in new[] { word, word.Replace("\\", "") })
            {
                Split(reading, found);
                Split(CollapseGlobSyntax(reading), found);
            }
        }
        return found;
    }

    /// <summary>Splits on spaces outside quotes and drops the quotes and cmd's caret, as a shell would.</summary>
    static IEnumerable<string> ShellWords(string line)
    {
        var word = new System.Text.StringBuilder();
        var quote = '\0';
        foreach (var c in line)
        {
            if (quote == '\0' && c is '"' or '\'') quote = c;
            else if (c == quote) quote = '\0';
            else if (c == ' ' && quote == '\0') { if (word.Length > 0) yield return word.ToString(); word.Clear(); }
            else if (c != '^') word.Append(c);
        }
        if (word.Length > 0) yield return word.ToString();
    }

    // {a,b} and [ab] become * and ? so the wildcard check sees the whole name.
    static string CollapseGlobSyntax(string word)
    {
        for (var i = 0; i < 4 && Braces.IsMatch(word); i++) word = Braces.Replace(word, "*");
        return Brackets.Replace(word, "?");
    }

    static void Split(string word, HashSet<string> found)
    {
        if (word.Length == 0) return;
        found.Add(word);
        var start = 0;
        for (var i = 0; i <= word.Length; i++)
        {
            if (i < word.Length && Array.IndexOf(Separators, word[i]) < 0) continue;
            if (i > start) found.Add(word[start..i]);                 // the piece between two separators
            if (i + 1 < word.Length) found.Add(word[(i + 1)..]);      // everything after a separator
            start = i + 1;
        }
        // A value glued to a short option: -f.env, -nfid_rsa.
        if (word.Length > 2 && word[0] == '-' && word[1] != '-')
            for (var k = 2; k < word.Length; k++) found.Add(word[k..]);
    }

    public static bool HasWildcard(string path) => path.Contains('*') || path.Contains('?');

    /// <summary>Could this glob expand to one of the sample secret names? A bare * or ** segment is a directory scope, not a name.</summary>
    public static bool CouldMatch(string pattern, IReadOnlyList<string> samples)
    {
        var segments = pattern.Split('/');
        foreach (var sample in samples)
        {
            if (sample.Contains('/'))
            {
                var tail = sample.Split('/');
                if (segments.Length >= tail.Length && segments[^tail.Length..].Zip(tail).All(p => p.First is not ("*" or "**") && Glob(p.First, p.Second)))
                    return true;
            }
            else if (segments.Any(s => s is not ("*" or "**") && HasWildcard(s) && Glob(s, sample))) return true;
        }
        return false;
    }

    // Classic two-pointer wildcard match: no backtracking blow-up on hostile patterns.
    static bool Glob(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = t; }
            else if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t])) { p++; t++; }
            else if (star >= 0) { p = star + 1; t = ++mark; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}

public sealed partial class PolicyEngine
{
    /// <summary>True when any path-like token or rev:path in the text names, or could expand to, a secret file.</summary>
    bool NamesSecret(string text)
    {
        foreach (var candidate in CommandPaths.Candidates(text))
        {
            var path = TextNorm.SoftPath(candidate);
            if (path.Length == 0) continue;
            if (IsSecretPath(path)) return true;
            if (CommandPaths.HasWildcard(path) && CommandPaths.CouldMatch(path, _c.SecretSamples)) return true;
        }
        return false;
    }

    // Text that reaches a sandbox command besides the command itself: extra arguments the runner appends
    // (test.run filter) and, for git, stdin, which "--stdin" reads revisions and paths from.
    PolicyDecision? CheckCommandInputs(Ctx c)
    {
        if (c.T.CommandMode != "sandbox") return null;
        foreach (var arg in c.T.CommandExtraArgs)
            foreach (var value in Strings(c.Args, arg))
                if (NamesSecret(value)) return SecretDeny();
        var git = c.T.CommandArgs.SelectMany(a => Strings(c.Args, a))
            .Any(cmd => Unquoted(TextNorm.Soft(cmd)).Split(' ')[0] is "git" or "git.exe");
        if (!git) return null;
        return Strings(c.Args, "stdin").Any(NamesSecret) ? SecretDeny() : null;
    }
}
