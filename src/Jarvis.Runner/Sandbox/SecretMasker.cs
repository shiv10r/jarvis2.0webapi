using System.Text.RegularExpressions;

namespace Jarvis.Runner.Sandbox;

/// <summary>Replaces secret values with [redacted] and counts the replacements.</summary>
public sealed class SecretMasker
{
    public const string Mask = "[redacted]";

    private static readonly Regex[] Patterns =
    [
        new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)", RegexOptions.Compiled),
        new(@"\bsk-[A-Za-z0-9_\-]{16,}", RegexOptions.Compiled),
        new(@"\bgh[pousr]_[A-Za-z0-9]{20,}", RegexOptions.Compiled),
        new(@"\bgithub_pat_[A-Za-z0-9_]{20,}", RegexOptions.Compiled),
        new(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled),
        new(@"\bxox[baprs]-[A-Za-z0-9\-]{10,}", RegexOptions.Compiled),
        new(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", RegexOptions.Compiled),
        new(@"(?i)\bbearer\s+[A-Za-z0-9._\-]{20,}", RegexOptions.Compiled),
        new(@"(?i)\b(api[_-]?key|secret|token|password|passwd)\b[""']?\s*[:=]\s*[""']?[^\s""']{8,}", RegexOptions.Compiled),
    ];

    private static readonly Regex SecretName = new(
        @"(?i)(KEY|TOKEN|SECRET|PASSWORD|PASSWD|CREDENTIAL|PRIVATE|AUTH|CONNECTION|DATABASE_URL|DSN|PAT$)", RegexOptions.Compiled);

    private readonly string[] _literals;

    public SecretMasker(IEnumerable<string>? literals = null) =>
        _literals = (literals ?? []).Where(l => l.Length >= 6).Distinct().OrderByDescending(l => l.Length).ToArray();

    /// <summary>Builds a masker that also hides the values of secret-looking environment variables.</summary>
    public static SecretMasker FromEnvironment(IReadOnlyDictionary<string, string> env) =>
        new(env.Where(kv => SecretName.IsMatch(kv.Key)).Select(kv => kv.Value));

    public (string Text, int Count) Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return (text, 0);
        var count = 0;
        foreach (var lit in _literals)
        {
            var idx = text.IndexOf(lit, StringComparison.Ordinal);
            while (idx >= 0)
            {
                count++;
                text = string.Concat(text.AsSpan(0, idx), Mask, text.AsSpan(idx + lit.Length));
                idx = text.IndexOf(lit, idx + Mask.Length, StringComparison.Ordinal);
            }
        }
        foreach (var re in Patterns)
        {
            var n = 0;
            text = re.Replace(text, _ => { n++; return Mask; });
            count += n;
        }
        return (text, count);
    }

    public bool ContainsSecret(string text) => Apply(text).Count > 0;
}
