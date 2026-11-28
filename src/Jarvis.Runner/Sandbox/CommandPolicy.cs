using System.Text;

namespace Jarvis.Runner.Sandbox;

public sealed record PolicyDecision(bool Ok, string Code, string Message, string Exe, IReadOnlyList<string> Args)
{
    public static PolicyDecision Deny(string code, string message) => new(false, code, message, "", []);
}

/// <summary>
/// Turns a command string into (exe, args) or a denial. There is no shell: chaining, pipes,
/// redirects, substitution and env expansion characters are rejected outright.
/// </summary>
public sealed class CommandPolicy(SandboxOptions options, PathJail jail)
{
    private const string Forbidden = ";&|<>^%`$!";
    private static readonly HashSet<string> SecretFilteredGitSubs = new(StringComparer.Ordinal) { "diff", "log", "show" };
    private static readonly string[] SecretExclusions = BuildSecretExclusions();

    public static IReadOnlyList<string> GitSecretExclusions => SecretExclusions;

    public PolicyDecision Check(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.Length > 500)
            return PolicyDecision.Deny("schema.invalid", "Command is empty or longer than 500 characters.");
        if (command.Any(c => char.IsControl(c) || Forbidden.Contains(c)))
            return PolicyDecision.Deny("blocked.command", "Shell chaining, pipes, redirects and expansion are not allowed.");
        var tokens = Tokenize(command);
        if (tokens is null || tokens.Count == 0) return PolicyDecision.Deny("blocked.command", "Unbalanced quotes.");

        var name = tokens[0];
        if (name.IndexOfAny(['/', '\\', ':']) >= 0)
            return PolicyDecision.Deny("blocked.command", "Run allow-listed binaries by bare name only.");
        var bare = StripExtension(name).ToLowerInvariant();
        if (!options.AllowedBinaries.Contains(bare))
            return PolicyDecision.Deny("blocked.command", $"'{bare}' is not on the allow-list.");

        var args = tokens.Skip(1).ToList();
        var rules = BinaryRules.Check(bare, args);
        if (!rules.Ok) return rules;
        var paths = CheckPathArgs(args, out var safeArgs, bare);
        if (!paths.Ok) return paths;

        var exe = ExecutableResolver.Find(bare, options, jail.Root);
        if (exe is null) return PolicyDecision.Deny("tool_unavailable", $"'{bare}' is not installed on this runner.");
        return new PolicyDecision(true, "", "", exe, safeArgs);
    }

    private PolicyDecision CheckPathArgs(IReadOnlyList<string> args, out IReadOnlyList<string> safeArgs, string bare)
    {
        var result = new List<string>(args.Count);
        safeArgs = result;
        var gitSub = bare == "git" && args.Count > 0 ? args[0] : "";
        foreach (var a in args)
        {
            if (a.Contains("://")) return PolicyDecision.Deny("blocked.command", "URLs are not allowed in a no-network command.");
            if (a.StartsWith('-') && !a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
                return PolicyDecision.Deny("blocked.command", "Attached option values and combined flags are not allowed.");
            var prefix = "";
            var candidate = a;
            if (a.StartsWith("--", StringComparison.Ordinal) && a.Contains('='))
            {
                prefix = a[..(a.IndexOf('=') + 1)];
                candidate = a[(a.IndexOf('=') + 1)..];
            }
            else if (a.StartsWith('-')) candidate = "";
            if (candidate.Length == 0) { result.Add(a); continue; }
            if (TrySecretRevPath(gitSub, candidate, out var revPath))
                return PolicyDecision.Deny("blocked.secret_file", $"Secret files are off limits: {revPath}");
            if (!LooksLikePath(candidate)) { result.Add(a); continue; }
            if (candidate.Contains("..")) return PolicyDecision.Deny("jail.path", "Parent traversal in a command argument is not allowed.");
            var r = jail.Resolve(candidate);
            if (!r.Ok) return PolicyDecision.Deny("jail.path", $"Argument '{candidate}': {r.Message}");
            switch (PathRules.Classify(r.Relative))
            {
                case PathClass.Git: return PolicyDecision.Deny("blocked.git_history", "The .git folder is off limits.");
                case PathClass.Secret: return PolicyDecision.Deny("blocked.secret_file", "Secret files are off limits.");
            }
            result.Add(prefix + r.FullPath);
        }
        return new PolicyDecision(true, "", "", "", []);
    }

    private static bool TrySecretRevPath(string gitSub, string candidate, out string revPath)
    {
        revPath = "";
        if (!SecretFilteredGitSubs.Contains(gitSub)) return false;
        var idx = candidate.IndexOf(':');
        if (idx <= 0 || idx == candidate.Length - 1) return false;
        var rev = candidate[..idx];
        if (rev.StartsWith('-')) return false;
        var path = candidate[(idx + 1)..];
        if (!IsSecretGitPath(path)) return false;
        revPath = candidate;
        return true;
    }

    private static bool IsSecretGitPath(string path)
    {
        var norm = path.Replace('\\', '/').TrimStart('/');
        if (norm.Length == 0) return false;
        foreach (var seg in norm.Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (PathRules.IsSecretName(seg)) return true;
        return false;
    }

    private static string[] BuildSecretExclusions()
    {
        var patterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ":(exclude).env", ":(exclude).env.*", ":(exclude)**/.env", ":(exclude)**/.env.*",
            ":(exclude)*.pem", ":(exclude)**/*.pem", ":(exclude)*.key", ":(exclude)**/*.key",
            ":(exclude)*.pfx", ":(exclude)**/*.pfx", ":(exclude)*.p12", ":(exclude)**/*.p12",
            ":(exclude)*.jks", ":(exclude)**/*.jks", ":(exclude)*.keystore", ":(exclude)**/*.keystore",
            ":(exclude)*.ppk", ":(exclude)**/*.ppk", ":(exclude)**/.ssh/**",
        };
        foreach (var name in new[] { "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", ".npmrc", ".netrc", ".pypirc", "credentials", "secrets.json" })
        {
            patterns.Add($":(exclude){name}");
            patterns.Add($":(exclude)**/{name}");
        }
        return patterns.OrderBy(p => p, StringComparer.Ordinal).ToArray();
    }

    private static bool LooksLikePath(string s) =>
        s.Contains('/') || s.Contains('\\') || s.StartsWith('.') || s.StartsWith('~') || Path.IsPathRooted(s);

    private static string StripExtension(string n) =>
        n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            ? n[..^4] : n;

    private static List<string>? Tokenize(string s)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        var quote = '\0';
        var has = false;
        foreach (var c in s)
        {
            if (quote != '\0') { if (c == quote) quote = '\0'; else sb.Append(c); }
            else if (c is '"' or '\'') { quote = c; has = true; }
            else if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0 || has) { tokens.Add(sb.ToString()); sb.Clear(); has = false; }
            }
            else sb.Append(c);
        }
        if (quote != '\0') return null;
        if (sb.Length > 0 || has) tokens.Add(sb.ToString());
        return tokens;
    }
}

/// <summary>Finds a binary on the host PATH, never inside the workspace and never relative to cwd.</summary>
public static class ExecutableResolver
{
    public static string? Find(string name, SandboxOptions o, string workspaceRoot)
    {
        if (!o.ParentEnvironment.TryGetValue("PATH", out var path)) return null;
        var exts = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd" } : new[] { "" };
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Path.IsPathRooted(dir)) continue;
            string full;
            try { full = Path.GetFullPath(dir); } catch (Exception) { continue; }
            if (IsUnder(full, workspaceRoot)) continue;
            foreach (var ext in exts)
            {
                var candidate = Path.Combine(full, name + ext);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static bool IsUnder(string p, string root) =>
        p.Equals(root, StringComparison.OrdinalIgnoreCase)
        || p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
