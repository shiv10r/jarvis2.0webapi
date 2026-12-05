using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

/// <summary>Input normalization and the strict path / URL / ref checks. No filesystem or network access.</summary>
public static class TextNorm
{
    static readonly Regex Reserved = new(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Short83 = new(@"~[0-9]", RegexOptions.CultureInvariant);
    static readonly Regex Pct = new(@"%[0-9a-fA-F]{2}", RegexOptions.CultureInvariant);
    static readonly Regex RefOk = new(@"^[A-Za-z0-9][A-Za-z0-9._/~^@-]{0,99}$", RegexOptions.CultureInvariant);

    public static bool IsInvisible(char c)
    {
        var cat = char.GetUnicodeCategory(c);
        return cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.Surrogate;
    }

    /// <summary>NFKC, invisible chars removed, lower-cased, whitespace collapsed. For pattern matching only.</summary>
    public static string Soft(string s)
    {
        string n;
        try { n = s.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { n = s; }
        var sb = new StringBuilder(n.Length);
        foreach (var c in n) { if (IsInvisible(c)) { if (c is '\n' or '\r' or '\t') sb.Append(' '); continue; } sb.Append(char.ToLowerInvariant(c)); }
        return Regex.Replace(sb.ToString(), @"\s+", " ", RegexOptions.CultureInvariant).Trim();
    }

    /// <summary>Soft canonical path for matching: backslash to slash, "." and ".." folded, trailing dots/spaces dropped.</summary>
    public static string SoftPath(string raw)
    {
        var s = Soft(raw.Replace('\\', '/'));
        var parts = new List<string>();
        foreach (var seg0 in s.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var seg = seg0.TrimEnd('.', ' ');
            if (seg0 == "." || seg.Length == 0 && seg0 != "..") continue;
            if (seg0 == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(seg);
        }
        return string.Join('/', parts);
    }

    /// <summary>Strict relative workspace path. Rejects anything the runner could resolve differently than we do.</summary>
    public static string? CheckRelativePath(string raw, LimitsConfig lim)
    {
        if (raw.Length == 0) return "empty path";
        var err = CheckChars(raw, lim);
        if (err != null) return err;
        var s = raw.Replace('\\', '/');
        if (s.StartsWith('/') || s.StartsWith('~') || s.Contains(':')) return "absolute or drive path";
        if (s.EndsWith('/')) s = s[..^1];
        var segs = s.Split('/');
        if (segs.Length > lim.MaxPathSegments) return "too many segments";
        foreach (var seg in segs) { err = CheckSegment(seg, false); if (err != null) return err; }
        return null;
    }

    /// <summary>Absolute host path for T3 tools. Same character rules, but must be absolute.</summary>
    public static string? CheckHostPath(string raw, LimitsConfig lim)
    {
        var err = CheckChars(raw, lim);
        if (err != null) return err;
        var s = raw.Replace('\\', '/');
        if (s.StartsWith("//")) return "UNC path";
        var rest = s;
        if (s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] == '/') rest = s[3..];
        else if (s.StartsWith('/')) rest = s[1..];
        else return "path must be absolute";
        if (rest.Contains(':')) return "stream or drive syntax";
        var segs = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length > lim.MaxPathSegments) return "too many segments";
        foreach (var seg in segs) { err = CheckSegment(seg, true); if (err != null) return err; }
        return null;
    }

    static string? CheckChars(string raw, LimitsConfig lim)
    {
        string n;
        try { n = raw.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { return "invalid unicode"; }
        if (!string.Equals(n, raw, StringComparison.Ordinal)) return "lookalike or non-normalized characters";
        foreach (var c in raw)
        {
            if (IsInvisible(c)) return "control or invisible character";
            if (!lim.AllowNonAsciiPaths && c > 126) return "non-ASCII character";
            if (c is '*' or '?' or '"' or '<' or '>' or '|') return "wildcard or reserved character";
        }
        if (Pct.IsMatch(raw)) return "percent-encoding";
        return null;
    }

    static string? CheckSegment(string seg, bool allowEmpty)
    {
        if (seg.Length == 0) return allowEmpty ? null : "empty segment";
        if (seg == "..") return "parent traversal";
        if (seg == ".") return null;
        if (seg.EndsWith('.') || seg.EndsWith(' ') || seg.StartsWith(' ')) return "trailing dot or space";
        if (Short83.IsMatch(seg)) return "8.3 short name";
        if (Reserved.IsMatch(seg)) return "reserved device name";
        return null;
    }

    public static string? CheckGlob(string raw, LimitsConfig lim)
    {
        var s = raw.Replace('\\', '/');
        if (s.Length > 100) return "glob too long";
        foreach (var c in s) if (IsInvisible(c) || c > 126) return "bad character";
        if (s.StartsWith('/') || s.StartsWith('~') || s.Contains(':') || s.Split('/').Contains("..")) return "glob escapes workspace";
        return null;
    }

    public static string? CheckRef(string raw) => RefOk.IsMatch(raw) && !raw.Contains("..") && !raw.Contains("//") && !raw.EndsWith('/') && !raw.EndsWith(".lock")
        ? null : "bad git ref";

    /// <summary>https only, ASCII host on the allow-list (exact or sub-domain), no IP literals, no userinfo, port 443.</summary>
    public static string? CheckUrl(string raw, IEnumerable<string> allowed)
    {
        if (raw.Length > 500) return "url too long";
        foreach (var c in raw) if (c <= 32 || c > 126 || c == '\\') return "bad character in url";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u)) return "not a url";
        if (u.Scheme != Uri.UriSchemeHttps) return "https only";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "userinfo not allowed";
        if (!u.IsDefaultPort) return "port not allowed";
        var host = u.IdnHost.ToLowerInvariant();
        if (host.Length == 0 || host.EndsWith('.') || !host.Contains('.')) return "bad host";
        if (host.Contains(':') || host.Contains('[') || host.All(ch => ch is (>= '0' and <= '9') or '.')) return "ip literal";
        foreach (var bad in new[] { ".local", ".localhost", ".internal", ".lan", ".home", ".corp" })
            if (host.EndsWith(bad, StringComparison.Ordinal)) return "private host";
        if (host == "localhost") return "private host";
        foreach (var a in allowed)
        {
            var d = a.ToLowerInvariant();
            if (host == d || host.EndsWith("." + d, StringComparison.Ordinal)) return null;
        }
        return "domain not on allow-list";
    }

    public static string HostOf(string raw) => Uri.TryCreate(raw, UriKind.Absolute, out var u) ? u.IdnHost.ToLowerInvariant() : "";
}
