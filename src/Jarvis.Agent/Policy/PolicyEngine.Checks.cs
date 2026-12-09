using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

public sealed partial class PolicyEngine
{
    static readonly Regex BranchOk = new(@"^jarvis/[A-Za-z0-9][A-Za-z0-9._/-]{0,79}$", RegexOptions.CultureInvariant);
    const string CmdMeta = ";&|`<>$\n\r";

    static IEnumerable<string> Strings(JsonElement args, string name)
    {
        if (!args.TryGetProperty(name, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.String) yield return v.GetString()!;
        else if (v.ValueKind == JsonValueKind.Array)
            foreach (var e in v.EnumerateArray()) if (e.ValueKind == JsonValueKind.String) yield return e.GetString()!;
    }

    static IEnumerable<string> AllStrings(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String: yield return e.GetString()!; break;
            case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) foreach (var s in AllStrings(x)) yield return s; break;
            case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) foreach (var s in AllStrings(p.Value)) yield return s; break;
        }
    }

    static bool Hit(PatternRule p, string input)
    {
        try { return p.Compiled!.IsMatch(input); }
        catch (RegexMatchTimeoutException) { return true; }   // fail closed
    }

    static bool Applies(PatternRule p, string tool) => p.Tools == null || p.Tools.Contains(tool);

    // 2. Blocked list: protected branches, history rewrite, cloud/db, captcha, passwords, secret files.
    PolicyDecision? CheckBlocked(Ctx c)
    {
        var t = c.T;
        var files = CheckProtectedFiles(c);
        if (files != null) return files;
        foreach (var arg in t.CommandArgs)
            foreach (var cmd in Strings(c.Args, arg))
            {
                var d = CheckCommand(c, cmd);
                if (d != null) return d;
            }
        if (CheckCommandInputs(c) is { } input) return input;
        if (t.BranchArg != null)
            foreach (var b in Strings(c.Args, t.BranchArg)) { var d = CheckBranch(b, c.R.Project?.BaseBranch); if (d != null) return d; }
        foreach (var p in _c.BlockedArgs)
            if (Applies(p, c.Name))
                foreach (var s in AllStrings(c.Args)) if (Hit(p, TextNorm.Soft(s))) return Deny(p.Rule, "That action is not allowed.");
        if (c.Level >= 3 && !t.Handoff) return Deny("blocked.a3", "Money, identity and legal actions are handed off, never executed.");
        return null;
    }

    // Password stores and git internals are never written. Secret files are never read, searched, patched or
    // written; only fs.delete may name one, and that still needs the user's tap.
    PolicyDecision? CheckProtectedFiles(Ctx c)
    {
        var t = c.T;
        var secretsOff = !(t.Writes && t.Destructive);
        foreach (var arg in t.PathArgs.Concat(t.HostPathArgs))
            foreach (var raw in Strings(c.Args, arg))
            {
                var p = TextNorm.SoftPath(raw);
                if (t.Writes)
                {
                    foreach (var s in _c.PasswordStorePaths) if (Hit(s, p)) return Deny("blocked.password_storage", "Jarvis never stores passwords.");
                    foreach (var s in _c.SelfModifyPaths) if (s.Rule.StartsWith("blocked.git") && Hit(s, p)) return Deny(s.Rule, "Git internals and history are off limits.");
                }
                if (secretsOff && IsSecretPath(p)) return SecretDeny();
            }
        foreach (var arg in t.GlobArgs)
            foreach (var raw in Strings(c.Args, arg))
                if (IsSecretPath(TextNorm.SoftPath(raw)) || IsSecretPath(TextNorm.SoftPath(raw.Replace("*", "").Replace("?", "")))) return SecretDeny();
        return null;
    }

    bool IsSecretPath(string softPath) => _c.SecretPaths.Any(s => Hit(s, softPath));
    PolicyDecision SecretDeny() => Deny("blocked.secret_file", "Secret and key files are never read or written by the agent.");

    // Quotes and cmd's caret vanish before a shell runs the line, so patterns are tried with and without them.
    static string Unquoted(string soft) => soft.Replace("\"", "").Replace("'", "").Replace("^", "");

    PolicyDecision? CheckBranch(string raw, string? baseBranch)
    {
        var low = TextNorm.Soft(raw);
        var prot = _c.ProtectedBranches.Concat(baseBranch is null ? [] : [baseBranch]).Select(TextNorm.Soft).ToList();
        if (raw != raw.Trim() || low != raw.ToLowerInvariant()) return Deny("blocked.git_history", "Branch name has hidden characters.");
        if (prot.Contains(low) || low.EndsWith("/main") || low.EndsWith("/master")) return Deny("blocked.protected_branch", "Pushing to a protected branch is not allowed.");
        if (raw.Contains("..") || raw.Contains("//") || raw.Contains('+') || raw.Contains(':') || raw.Contains("@{") || raw.StartsWith('-'))
            return Deny("blocked.git_history", "Refspec tricks, force and delete are not allowed.");
        if (!BranchOk.IsMatch(raw) || raw.EndsWith('/') || raw.EndsWith('.') || raw.EndsWith(".lock"))
            return Deny("blocked.protected_branch", "Only jarvis/<task> branches can be pushed.");
        return null;
    }

    PolicyDecision? CheckCommand(Ctx c, string cmd)
    {
        var soft = TextNorm.Soft(cmd);
        var bare = Unquoted(soft);
        foreach (var p in _c.BlockedCommands)
            if (Applies(p, c.Name) && (Hit(p, soft) || Hit(p, bare))) return Deny(p.Rule, "That command is blocked.");
        foreach (var ch in cmd)
            if (CmdMeta.Contains(ch) || ch > 126 || (TextNorm.IsInvisible(ch) && ch != '\t'))
                return Deny("blocked.command", "Shell chaining, redirects and unusual characters are not allowed.");
        if (c.T.CommandMode == "sandbox" && NamesSecret(cmd)) return SecretDeny();
        if (c.T.CommandMode == "host")
        {
            return _c.HostAllowedCommands.Any(h => TextNorm.Soft(h) == soft) ? null
                : Deny("blocked.command", "Command is not on the owner's host allow-list.");
        }
        var first = soft.Split(' ')[0];
        if (first.EndsWith(".exe")) first = first[..^4];
        if (first.Length == 0 || first.Contains('/') || first.Contains('\\') || !_c.AllowedBinaries.Contains(first))
            return Deny("blocked.command", "Program is not on the allow-list.");
        return null;
    }

    // 3. Self-modification: policy files, tier tables, allow-lists, guard rules, sandbox settings, eval thresholds.
    PolicyDecision? CheckSelfModify(Ctx c)
    {
        var t = c.T;
        var paths = t.Writes ? t.PathArgs : [];
        foreach (var arg in paths.Concat(t.CommandMode == "host" ? t.HostPathArgs : []))
            foreach (var raw in Strings(c.Args, arg))
            {
                var p = TextNorm.SoftPath(raw);
                foreach (var s in _c.SelfModifyPaths) if (s.Rule == "blocked.self_modify" && Hit(s, p)) return Deny(s.Rule, "Policy, guard and sandbox settings are edited by the owner by hand.");
            }
        foreach (var arg in t.CommandArgs)
            foreach (var cmd in Strings(c.Args, arg))
            {
                var soft = TextNorm.Soft(cmd).Replace('\\', '/');
                var bare = Unquoted(soft);
                foreach (var s in _c.SelfModifyCommands) if (Hit(s, soft) || Hit(s, bare)) return Deny("blocked.self_modify", "Policy, guard and sandbox settings are edited by the owner by hand.");
            }
        return null;
    }

    // 6. Path and domain jail.
    PolicyDecision? CheckJail(Ctx c)
    {
        var t = c.T;
        var lim = _c.Limits;
        foreach (var arg in t.PathArgs)
            foreach (var raw in Strings(c.Args, arg)) { var e = TextNorm.CheckRelativePath(raw, lim); if (e != null) return Deny("jail.path", "Path is not allowed: " + e + "."); }
        foreach (var arg in t.HostPathArgs)
            foreach (var raw in Strings(c.Args, arg)) { var e = TextNorm.CheckHostPath(raw, lim); if (e != null) return Deny("jail.path", "Host path is not allowed: " + e + "."); }
        foreach (var arg in t.GlobArgs)
            foreach (var raw in Strings(c.Args, arg)) { var e = TextNorm.CheckGlob(raw, lim); if (e != null) return Deny("jail.path", "Glob is not allowed: " + e + "."); }
        foreach (var arg in t.RefArgs)
            foreach (var raw in Strings(c.Args, arg)) if (TextNorm.CheckRef(raw) != null) return Deny("schema.invalid", "Bad git ref.");
        if (t.UrlArgs.Count > 0)
        {
            var allowed = AllowedDomains(c);
            foreach (var arg in t.UrlArgs)
                foreach (var raw in Strings(c.Args, arg)) { var e = TextNorm.CheckUrl(raw, allowed); if (e != null) return Deny("jail.domain", "URL is not allowed: " + e + "."); }
        }
        return null;
    }

    List<string> AllowedDomains(Ctx c)
    {
        var project = c.R.Project?.AllowedDomains ?? [];
        if (c.Args.TryGetProperty("service", out var s) && s.ValueKind == JsonValueKind.String && _c.Domains.ByService.TryGetValue(s.GetString()!, out var svc))
            return svc;
        return (c.T.Domains == "runner" ? _c.Domains.Runner : _c.Domains.Global).Concat(project).ToList();
    }
}
