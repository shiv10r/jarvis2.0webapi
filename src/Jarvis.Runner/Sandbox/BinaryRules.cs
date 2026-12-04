namespace Jarvis.Runner.Sandbox;

/// <summary>Per-binary subcommand and flag allow-lists. Default deny.</summary>
public static class BinaryRules
{
    private static readonly HashSet<string> GitSub = new(StringComparer.Ordinal)
        { "status", "diff", "log", "show", "add", "commit", "branch", "switch", "rev-parse", "ls-files" };
    private static readonly HashSet<string> GitHistory = new(StringComparer.Ordinal)
        { "reset", "rebase", "clean", "filter-branch", "reflog", "gc", "prune", "update-ref", "replace", "restore", "checkout" };
    private static readonly HashSet<string> GitNetwork = new(StringComparer.Ordinal)
        { "push", "pull", "fetch", "clone", "remote", "submodule", "ls-remote" };
    private static readonly string[] GitBadFlags =
        ["--git-dir", "--work-tree", "--exec-path", "--output", "--ext-diff", "--textconv", "--upload-pack",
         "--receive-pack", "--exec", "--namespace", "--super-prefix"];
    private static readonly string[] GitHistoryFlags =
        ["-f", "--force", "--force-with-lease", "--amend"];
    private static readonly string[] GitBranchFlags = ["-d", "-D", "--delete", "-m", "-M", "--move", "-c", "-C", "--copy"];

    public static PolicyDecision Check(string bin, IReadOnlyList<string> args) => bin switch
    {
        "git" => Git(args),
        "dotnet" => Sub(bin, args, ["build", "test", "--version", "--info", "--list-sdks"]),
        "npm" => Npm(args),
        "node" => Node(args),
        "python" or "python3" => Python(args),
        "pytest" => NoFlags(args, ["-c", "-p", "--confcutdir"]),
        _ => PolicyDecision.Deny("blocked.command", $"No rules for '{bin}'."),
    };

    private static PolicyDecision Ok() => new(true, "", "", "", []);

    private static PolicyDecision Sub(string bin, IReadOnlyList<string> args, string[] allowed) =>
        args.Count > 0 && allowed.Contains(args[0])
            ? Ok()
            : PolicyDecision.Deny("blocked.command", $"'{bin} {(args.Count > 0 ? args[0] : "")}' is not allowed.");

    private static PolicyDecision Npm(IReadOnlyList<string> args)
    {
        if (args.Count > 1 && args[0] is "run" or "run-script" && args[1] is "preinstall" or "postinstall" or "prepare"
            or "prepublish" or "prepublishOnly" or "prepack" or "postpack")
            return PolicyDecision.Deny("blocked.command", "Lifecycle scripts are not allowed.");
        return Sub("npm", args, ["run", "run-script", "test", "t", "ls", "--version"]);
    }

    private static PolicyDecision NoFlags(IReadOnlyList<string> args, string[] bad) =>
        args.Any(a => bad.Any(b => a == b || a.StartsWith(b + "=", StringComparison.Ordinal)))
            ? PolicyDecision.Deny("blocked.command", "Flag not allowed.")
            : Ok();

    private static PolicyDecision Git(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return PolicyDecision.Deny("blocked.command", "git needs a subcommand.");
        if (args.Count == 1 && args[0] == "--version") return Ok();
        var sub = args[0];
        if (sub.StartsWith('-')) return PolicyDecision.Deny("blocked.command", "git global options are not allowed.");
        if (GitNetwork.Contains(sub)) return PolicyDecision.Deny("blocked.command", $"git {sub} needs network and an approved grant.");
        if (GitHistory.Contains(sub)) return PolicyDecision.Deny("blocked.git_history", $"git {sub} rewrites or discards history.");
        if (!GitSub.Contains(sub)) return PolicyDecision.Deny("blocked.command", $"git {sub} is not allowed.");
        foreach (var a in args.Skip(1))
        {
            if (GitBadFlags.Any(f => a == f || a.StartsWith(f + "=", StringComparison.Ordinal)))
                return PolicyDecision.Deny("blocked.command", $"git flag {a} is not allowed.");
            if (GitHistoryFlags.Contains(a) || (sub == "branch" && GitBranchFlags.Contains(a)))
                return PolicyDecision.Deny("blocked.git_history", $"git flag {a} is not allowed.");
        }
        return Ok();
    }

    private static PolicyDecision Node(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return PolicyDecision.Deny("blocked.command", "node needs a script.");
        string[] inline = ["-e", "-p", "--eval", "--print", "-r", "--require", "--import", "--input-type"];
        foreach (var a in args)
        {
            if (!a.StartsWith('-')) break; // first non-flag is the script; the rest belong to it
            if (inline.Any(f => a == f || a.StartsWith(f + "=", StringComparison.Ordinal)) || a.StartsWith("--inspect", StringComparison.Ordinal))
                return Bad();
        }
        return Ok();
    }

    private static PolicyDecision Python(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return PolicyDecision.Deny("blocked.command", "python needs a script or -m.");
        if (args[0] is "--version" or "-V") return Ok();
        if (args[0] == "-m") return args.Count > 1 && args[1] is "pytest" or "unittest" ? Ok() : Bad();
        return args[0].StartsWith('-') ? Bad() : Ok();
    }

    private static PolicyDecision Bad() => PolicyDecision.Deny("blocked.command", "Inline code and unsafe flags are not allowed.");
}
