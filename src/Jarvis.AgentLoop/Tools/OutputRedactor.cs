using System.Text.RegularExpressions;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Masks secrets in text that came from a child process before it reaches the run log or the model provider.
/// Two layers: the literal values of this process's own secret-looking settings, and common secret shapes (key=value pairs, well-known key prefixes, JWTs, URL credentials).
/// </summary>
public static class OutputRedactor
{
    public const string Mask = "[redacted]";
    private static readonly string[] SecretWords = ["KEY", "TOKEN", "SECRET", "PASSWORD", "PASSWD", "PIN", "CONNECTION", "CREDENTIAL"];
    private const RegexOptions Opts = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase;

    // NonBacktracking does not support look-behind, so each shape keeps its label in a group and only the value is replaced.
    private static readonly Regex[] Pairs =
    [
        new(@"(?<label>(api[_-]?key|token|secret|password|passwd|pwd|authorization|bearer|connection[_-]?string|accountkey|sharedaccesskey)\s*[""']?\s*[:=]\s*[""']?)(?<value>(?:(?:bearer|basic)\s+)?[^\s;,""']{4,})(?<tail>)", Opts),
        new(@"(?<label>\bbearer\s+)(?<value>[A-Za-z0-9._~+/=-]{8,})(?<tail>)", Opts),
        new(@"(?<label>://[^/\s:@]+:)(?<value>[^@\s/]{3,})(?<tail>@)", Opts),
    ];

    private static readonly Regex[] Whole =
    [
        new(@"\b(gsk|sk|pk|rk|ghp|gho|github_pat|xox[abprs]|AIza)[-_][A-Za-z0-9_-]{10,}", Opts),
        new(@"\b(AKIA|ASIA)[0-9A-Z]{16}\b", Opts),
        new(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", Opts),
        new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)", Opts),
    ];

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var literal in OwnSecretValues()) text = text.Replace(literal, Mask, StringComparison.Ordinal);
        foreach (var rx in Pairs) text = rx.Replace(text, m => m.Groups["label"].Value + Mask + m.Groups["tail"].Value);
        foreach (var rx in Whole) text = rx.Replace(text, Mask);
        return text;
    }

    /// <summary>
    /// True when the text holds a recognisable key (well-known prefixes, private key blocks, JWTs) or one of this process's own secrets.
    /// Narrower than <see cref="Redact"/>: ordinary code such as "password = input" does not count. Used to refuse a commit.
    /// </summary>
    public static bool ContainsKeyMaterial(string text) =>
        Whole.Any(rx => rx.IsMatch(text)) || OwnSecretValues().Any(v => text.Contains(v, StringComparison.Ordinal));

    private static IEnumerable<string> OwnSecretValues()
    {
        var list = new List<string>();
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            var name = (string)e.Key;
            if (e.Value is not string value || value.Length < 6) continue;
            if (SecretWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) list.Add(value);
        }
        return list.OrderByDescending(v => v.Length); // longest first, so a value that contains another is masked whole
    }
}
