using System.Text.RegularExpressions;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// One repository that passed the safety checks. Deny by default: the folder must be inside the workspace jail, hold a real .git folder that
/// points nowhere else, have only well-known harmless settings in its config, and no submodules. Anything else is refused before git reads it.
/// </summary>
internal sealed class GitRepo
{
    private const int MaxGitDirEntries = 100_000;

    // Everything not listed is refused: that covers hooks, filters, diff and merge drivers, pagers, editors, helpers, includes, aliases,
    // signing programs, extensions, promisor remotes and whatever a later git version adds.
    private static readonly Regex AllowedKey = new(
        @"^(core\.(repositoryformatversion|filemode|bare|logallrefupdates|symlinks|ignorecase|autocrlf|eol|safecrlf|precomposeunicode|longpaths|fscache|quotepath)"
        + @"|user\.(name|email)|init\.defaultbranch|gui\.(wmstate|geometry)|lfs\.repositoryformatversion"
        + @"|pull\.(rebase|ff)|push\.(default|autosetupremote)|fetch\.prune"
        + @"|remote\..+\.(url|fetch|pushurl|gh-resolved|tagopt|prune)|branch\..+\.(remote|merge|rebase|vscode-merge-base|github-pr-owner-number))$",
        RegexOptions.NonBacktracking);

    private readonly GitProcess git;
    private readonly List<(string, string)> extra = [];

    private GitRepo(GitProcess git, Workspace ws, string dir)
    {
        this.git = git;
        Workspace = ws;
        Dir = dir;
        var relative = Path.GetRelativePath(ws.Root, dir).Replace('\\', '/');
        Prefix = relative == "." ? "" : relative + "/";
    }

    public Workspace Workspace { get; }
    public string Dir { get; }
    /// <summary>The repository's folder relative to the workspace root, "" or ending in "/".</summary>
    public string Prefix { get; }
    public string GitDir => Path.Combine(Dir, ".git");

    /// <summary>True when a repository path may be shown or committed: not a secret, not a protected folder and not reached through a link.</summary>
    public bool IsVisible(string path) => Workspace.Resolve(Prefix + path, out _) is not null;

    public Task<GitOutput> RunAsync(IEnumerable<string> args, CancellationToken ct, int cap = GitProcess.DefaultCap) => git.RunAsync(Dir, extra, args, ct, cap);

    public string PrivateFile(string name, string content) => git.PrivateFile(name, content);

    public static async Task<GitRepo> OpenAsync(GitProcess git, Workspace ws, string? repo, CancellationToken ct)
    {
        var dir = ws.Root;
        if (!string.IsNullOrWhiteSpace(repo) && repo != ".")
        {
            dir = ws.Resolve(repo, out var why) ?? throw new GitRefusal(why);
            if (!Directory.Exists(dir)) throw new GitRefusal("not_a_directory");
        }
        var result = new GitRepo(git, ws, Path.TrimEndingDirectorySeparator(dir));
        CheckLayout(result.GitDir);
        await result.CheckConfigAsync(ct);
        await result.CheckNoSubmodulesAsync(ct);
        return result;
    }

    private static void CheckLayout(string gitDir)
    {
        var info = new DirectoryInfo(gitDir);
        if (File.Exists(gitDir)) throw new GitRefusal("unsafe_repository"); // "gitdir: elsewhere"
        if (!info.Exists) throw new GitRefusal("not_a_repository");
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new GitRefusal("unsafe_repository");
        foreach (var name in new[] { "commondir", "config.worktree", "modules", "objects/info/alternates", "objects/info/http-alternates" })
            if (Path.Exists(Path.Combine(gitDir, name))) throw new GitRefusal("unsafe_repository");
        if (!File.Exists(Path.Combine(gitDir, "HEAD")) || !File.Exists(Path.Combine(gitDir, "config"))) throw new GitRefusal("not_a_repository");

        // A link anywhere inside .git would let git read or write outside the workspace. Links are never walked into.
        var pending = new Stack<DirectoryInfo>([info]);
        var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var seen = 0;
        while (pending.Count > 0)
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos("*", all))
            {
                if (++seen > MaxGitDirEntries || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new GitRefusal("unsafe_repository");
                if (entry is DirectoryInfo sub) pending.Push(sub);
            }
    }

    private async Task CheckConfigAsync(CancellationToken ct)
    {
        var listed = await git.ReadConfigAsync(Path.Combine(GitDir, "config"), ct);
        if (!listed.Ok || listed.Truncated) throw new GitRefusal("unsafe_repo_config: unreadable");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in listed.Entries())
        {
            var split = entry.IndexOf('\n');
            var key = split < 0 ? entry : entry[..split];
            var value = split < 0 ? "true" : entry[(split + 1)..];
            if (!AllowedKey.IsMatch(key) || (key == "core.bare" && value != "false") || (key == "core.repositoryformatversion" && value != "0"))
                throw new GitRefusal("unsafe_repo_config: " + Label(key));
            keys.Add(key);
        }
        // The computer's own config is switched off, so fill in only what the repository does not say itself.
        if (!keys.Contains("user.name")) extra.Add(("user.name", "Jarvis"));
        if (!keys.Contains("user.email")) extra.Add(("user.email", "jarvis@localhost"));
        if (!keys.Contains("core.autocrlf") && OperatingSystem.IsWindows()) extra.Add(("core.autocrlf", "true")); // Git for Windows' usual default
    }

    // Section and setting name only: the middle part of a key is free text chosen by whoever wrote the repository.
    private static string Label(string key)
    {
        var parts = key.Split('.');
        var label = parts.Length > 1 ? parts[0] + "." + parts[^1] : parts[0];
        return new string(label.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-').Take(60).ToArray());
    }

    // git looks inside a submodule with the submodule's own config, which none of the checks above have seen.
    private async Task CheckNoSubmodulesAsync(CancellationToken ct)
    {
        var index = await RunAsync(["ls-files", "--stage", "-z"], ct, cap: 8_000_000);
        if (!index.Ok) throw new GitRefusal("git_failed");
        if (index.Truncated) throw new GitRefusal("repository_too_large");
        if (index.Entries().Any(e => e.StartsWith("160000 ", StringComparison.Ordinal))) throw new GitRefusal("submodules_not_supported");
    }
}
