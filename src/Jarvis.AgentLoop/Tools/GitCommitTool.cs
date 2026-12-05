using System.Text;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// git.commit (T2, so it always asks): stages only the listed files and commits only those. A commit never lands on main or any other
/// branch that is not jarvis/*: a new jarvis/&lt;name&gt; branch is made first. No amend, no force, no push. Every check runs before anything changes.
/// </summary>
internal sealed class GitCommitTool(Workspace ws, TimeSpan limit, PlanGuard? guard = null) : LocalGitTools.GitTool(ws, limit)
{
    private const int MaxPaths = 100;
    private const int MaxMessage = 200;
    internal const long MaxFileBytes = 2_000_000;
    private const int MaxPathChars = 20_000; // stays well under the operating system's command line limit
    private const string Heads = "refs/heads/";

    public override ToolSpec Spec { get; } = new("git.commit",
        "Commit the listed files (paths relative to the repository) with a message. Anywhere except a jarvis/ branch, a new branch jarvis/<task> is made first. Never pushes. Asks the person every time.",
        """{"type":"object","properties":{"repo":{"type":"string"},"message":{"type":"string","minLength":1,"maxLength":200},"paths":{"type":"array","items":{"type":"string","maxLength":400}},"task":{"type":"string","maxLength":100}},"required":["message","paths"]}""");
    public override string Tier => "T2";

    protected override async Task<ToolResult> ExecuteAsync(GitRepo repo, JsonElement args, CancellationToken ct)
    {
        var message = Str(args, "message")?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > MaxMessage || message.Contains('\0')) return new(false, "message_invalid");
        if (OutputRedactor.ContainsKeyMaterial(message)) return new(false, "blocked.secret_in_content");
        var paths = ReadPaths(args);
        if (paths is null) return new(false, "paths_invalid");

        foreach (var marker in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply", "sequencer" })
            if (Path.Exists(Path.Combine(repo.GitDir, marker))) return new(false, "operation_in_progress");
        var (current, head) = await ReadHeadAsync(repo, ct);
        if (current is null) return new(false, "detached_head");

        // The branch and the files must still be the ones the person was shown.
        string? approved = null;
        if (guard is not null && !guard.Matches(args.GetRawText(), approved = await GitCommitPlan.HashAsync(repo, args, paths, ct)))
            return new(false, GitCommitPlan.Changed);

        var toAdd = new List<string>();
        foreach (var path in paths)
        {
            var check = await CheckPathAsync(repo, path, head, ct);
            if (check.Problem is not null) return new(false, check.Problem);
            if (check.Add) toAdd.Add(path);
        }
        if (await HasFilterAsync(repo, paths, ct)) return new(false, "filtered_file: a file uses a git filter (for example LFS), commit it yourself");

        // Looked at once more right before anything changes: the checks above take a while with many files.
        if (approved is not null && await GitCommitPlan.HashAsync(repo, args, paths, ct) != approved) return new(false, GitCommitPlan.Changed);

        string? created = null;
        var committed = false;
        try
        {
            var branch = current[Heads.Length..];
            if (!branch.StartsWith("jarvis/", StringComparison.Ordinal))
                branch = created = await NewBranchAsync(repo, Slug(args), head, ct);

            if (toAdd.Count > 0 && !(await repo.RunAsync(["add", "--", .. toAdd], ct)).Ok) return new(false, "add_failed: a listed file may be ignored");
            if (head is not null && (await repo.RunAsync(["diff", "--cached", "--quiet", "--no-ext-diff", "--no-textconv", head, "--", .. paths], ct)).Ok)
                return new(false, "nothing_to_commit");

            var file = repo.PrivateFile("message", message + "\n");
            var commit = await repo.RunAsync(["commit", "-q", "--no-verify", "--no-gpg-sign", "--no-status", "--only", "-F", file, "--", .. paths], ct);
            if (!commit.Ok) return new(false, "commit_failed");
            committed = true;

            var sha = await repo.RunAsync(["rev-parse", "--short", "HEAD"], ct);
            var files = await repo.RunAsync(["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "--root", "HEAD"], ct);
            return Json(new { commit = sha.Stdout.Trim(), branch, files = files.Entries().Count, message });
        }
        finally
        {
            if (created is not null && !committed) await UndoBranchAsync(repo, current, created, head);
        }
    }

    /// <summary>The listed files, or null when the list is missing, empty, too long or not all text.</summary>
    internal static List<string>? ReadPaths(JsonElement args)
    {
        if (!args.TryGetProperty("paths", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > MaxPaths
            || list.EnumerateArray().Any(p => p.ValueKind != JsonValueKind.String)
            || list.EnumerateArray().Sum(p => p.GetString()!.Length + 3) > MaxPathChars) return null;
        return list.EnumerateArray().Select(p => p.GetString()!.Replace('\\', '/')).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The branch HEAD is on (null when detached) and its commit (null when the repository has none yet).</summary>
    internal static async Task<(string? Ref, string? Commit)> ReadHeadAsync(GitRepo repo, CancellationToken ct)
    {
        var symbolic = await repo.RunAsync(["symbolic-ref", "-q", "HEAD"], ct);
        var current = symbolic.Stdout.Trim();
        var rev = await repo.RunAsync(["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], ct);
        return (symbolic.Ok && current.StartsWith(Heads, StringComparison.Ordinal) ? current : null, rev.Ok ? rev.Stdout.Trim() : null);
    }

    /// <summary>The branch a commit made now would land on, without making it.</summary>
    internal static async Task<string> TargetBranchAsync(GitRepo repo, JsonElement args, string current, CancellationToken ct)
    {
        var branch = current[Heads.Length..];
        if (branch.StartsWith("jarvis/", StringComparison.Ordinal)) return branch;
        var slug = Slug(args);
        for (var i = 1; i <= 20; i++)
        {
            var name = BranchName(slug, i);
            if (!await IsTakenAsync(repo, name, ct)) return name;
        }
        return "(no free branch name)";
    }

    private static string BranchName(string slug, int i) => "jarvis/" + slug + (i == 1 ? "" : "-" + i);

    // A name already in use is taken. So is a planted symbolic ref, even a dangling one: writing "through" it would
    // create or move a branch with another name, such as main.
    private static async Task<bool> IsTakenAsync(GitRepo repo, string name, CancellationToken ct) =>
        (await repo.RunAsync(["symbolic-ref", "-q", Heads + name], ct)).Ok || (await repo.RunAsync(["show-ref", "--verify", "--quiet", Heads + name], ct)).Ok;

    /// <summary>A listed path must be exactly one file: present in the work tree, or tracked and deleted. Never a folder, a pattern or a secret.</summary>
    internal static async Task<(string? Problem, bool Add, bool InIndex, bool InHead)> CheckPathAsync(GitRepo repo, string path, string? head, CancellationToken ct)
    {
        static (string?, bool, bool, bool) No(string problem) => (problem, false, false, false);
        if (path.Length == 0 || path.StartsWith('/') || path.EndsWith('/') || path.Contains("//")) return No("path_invalid");
        var full = repo.Workspace.Resolve(repo.Prefix + path, out var why);
        if (full is null) return No(why);
        if (Directory.Exists(full)) return No("path_is_folder");

        var index = await repo.RunAsync(["ls-files", "-z", "--", path], ct);
        var tree = head is null ? null : await repo.RunAsync(["ls-tree", "-r", "-z", "--name-only", head, "--", path], ct);
        if (!index.Ok || tree is { Ok: false }) return No("git_failed");
        var tracked = index.Entries().Concat(tree?.Entries() ?? []).ToList();
        if (tracked.Any(t => t != path)) return No("path_is_folder"); // it also names files underneath
        var (inIndex, inHead) = (index.Entries().Count > 0, tree?.Entries().Count > 0);

        if (!File.Exists(full)) return tracked.Count == 0 ? No("not_found") : (null, inIndex, inIndex, inHead);
        if (!ExactCase(repo.Dir, path)) return No("path_case");
        if (new FileInfo(full).Length > MaxFileBytes) return No("too_large");
        return OutputRedactor.ContainsKeyMaterial(await File.ReadAllTextAsync(full, Encoding.Latin1, ct)) ? No("blocked.secret_in_content") : (null, true, inIndex, inHead);
    }

    // On a case-blind file system "A.txt" would open a.txt but be committed as a second file.
    private static bool ExactCase(string dir, string path)
    {
        foreach (var segment in path.Split('/'))
        {
            if (!Directory.EnumerateFileSystemEntries(dir).Any(e => Path.GetFileName(e) == segment)) return false;
            dir = Path.Combine(dir, segment);
        }
        return true;
    }

    private static async Task<bool> HasFilterAsync(GitRepo repo, List<string> paths, CancellationToken ct)
    {
        var attr = await repo.RunAsync(["check-attr", "-z", "filter", "--", .. paths], ct);
        if (!attr.Ok) throw new GitRefusal("git_failed");
        var parts = attr.Entries(); // path, attribute, value
        return Enumerable.Range(0, parts.Count / 3).Any(i => parts[i * 3 + 2] is not ("unspecified" or "unset"));
    }

    /// <summary>Makes a branch that did not exist and points HEAD at it. The work tree is not touched.</summary>
    private static async Task<string> NewBranchAsync(GitRepo repo, string slug, string? head, CancellationToken ct)
    {
        for (var i = 1; i <= 20; i++)
        {
            var name = BranchName(slug, i);
            if (await IsTakenAsync(repo, name, ct)) continue;
            // The empty last value means "only if it does not exist".
            if (head is not null && !(await repo.RunAsync(["update-ref", Heads + name, head, ""], ct)).Ok) continue;
            if (!(await repo.RunAsync(["symbolic-ref", "HEAD", Heads + name], ct)).Ok) break;
            return name;
        }
        throw new GitRefusal("branch_failed");
    }

    // Only the branch this very call made, and only while it still has no commit of its own.
    private static async Task UndoBranchAsync(GitRepo repo, string previous, string created, string? head)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var tip = await repo.RunAsync(["rev-parse", "--verify", "--quiet", Heads + created], cleanup.Token);
        if (tip.Ok && tip.Stdout.Trim() != head) return;
        await repo.RunAsync(["symbolic-ref", "HEAD", previous], cleanup.Token);
        if (head is not null) await repo.RunAsync(["update-ref", "-d", Heads + created, head], cleanup.Token);
    }

    // From "task" when given, otherwise from the message.
    private static string Slug(JsonElement args)
    {
        var text = Str(args, "task") ?? Str(args, "message")?.Trim() ?? "";
        var slug = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c)) slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= 40) break;
        }
        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? "change" : result;
    }
}
