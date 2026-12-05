using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.AgentLoop.Tools;

/// <summary>What the person is shown for a git.commit, and the fingerprint of it. An empty <see cref="Hash"/> never matches, so the commit is refused.</summary>
public sealed record GitCommitPreview(string Text, string Hash);

/// <summary>
/// The approval card of git.commit: the branch the commit will go to, every listed file with its line counts, and a clipped diff with secrets
/// masked. <see cref="HashAsync"/> fingerprints the branch, the commit it points at and the bytes of every listed file (or its absence); the
/// tool refuses with <see cref="Changed"/> if that differs from what was shown (see <see cref="PlanGuard"/>).
/// </summary>
public static class GitCommitPlan
{
    public const string Changed = "plan_changed: the files or the branch are not what was approved, ask again";

    private const string Heads = "refs/heads/";
    private const int DiffBudget = 8_000;   // shared between the files, so a long list cannot make a huge card
    private const int MinPerFile = 150;
    private const int MaxPerFile = 3_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60); // up to 100 files, a few git calls each

    public static async Task<GitCommitPreview> BuildAsync(Workspace ws, string argsJson, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Limit);
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var args = doc.RootElement;
            var paths = args.ValueKind == JsonValueKind.Object ? GitCommitTool.ReadPaths(args) : null;
            if (paths is null) return Unreadable("paths_invalid");
            var name = args.TryGetProperty("repo", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            using var git = new GitProcess(ws);
            var repo = await GitRepo.OpenAsync(git, ws, name, deadline.Token);

            // Hashed before and after reading: the text and the hash must describe the same files.
            var before = await HashAsync(repo, args, paths, deadline.Token);
            var text = await DescribeAsync(repo, args, paths, deadline.Token);
            return await HashAsync(repo, args, paths, deadline.Token) == before ? new(text, before) : Unreadable("files_changing");
        }
        catch (GitRefusal e) { return Unreadable(e.Message); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Unreadable("timed_out"); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return Unreadable(e.GetType().Name); }
    }

    private static GitCommitPreview Unreadable(string code) => new($"The changes could not be read ({code}). The commit will be refused.", "");

    internal static async Task<string> HashAsync(GitRepo repo, JsonElement args, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var (current, head) = await GitCommitTool.ReadHeadAsync(repo, ct);
        var target = current is null ? "" : await GitCommitTool.TargetBranchAsync(repo, args, current, ct);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Feed(string s) => sha.AppendData(Encoding.UTF8.GetBytes(s + "\0"));
        Feed("git.commit"); Feed(repo.Prefix); Feed(current ?? "(detached)"); Feed(head ?? "-"); Feed(target);
        foreach (var path in paths) { Feed(path); Feed(Fingerprint(repo, path)); }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    // A refused path is never opened. A file that cannot be read throws, which refuses the commit.
    private static string Fingerprint(GitRepo repo, string path)
    {
        var full = repo.Workspace.Resolve(repo.Prefix + path, out var why);
        if (full is null) return "refused:" + why;
        if (Directory.Exists(full)) return "folder";
        if (!File.Exists(full)) return "absent";
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        return stream.Length > GitCommitTool.MaxFileBytes ? "too_large" : "sha256:" + Convert.ToHexString(SHA256.HashData(stream));
    }

    private static async Task<string> DescribeAsync(GitRepo repo, JsonElement args, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var (current, head) = await GitCommitTool.ReadHeadAsync(repo, ct);
        var text = new StringBuilder();
        if (repo.Prefix.Length > 0) text.Append("Repository: ").Append(Shown(repo.Prefix.TrimEnd('/'))).Append('\n');
        if (current is null) text.Append("Branch: (detached HEAD, the commit will be refused)\n");
        else
        {
            var from = current[Heads.Length..];
            var target = await GitCommitTool.TargetBranchAsync(repo, args, current, ct);
            text.Append("Branch: ").Append(Shown(target));
            if (target != from) text.Append(" (new, from ").Append(Shown(from)).Append(')');
            text.Append('\n');
        }

        text.Append("Files (").Append(paths.Count).Append("):\n");
        var diffs = new StringBuilder();
        var share = Math.Clamp(DiffBudget / paths.Count, MinPerFile, MaxPerFile);
        foreach (var path in paths)
        {
            text.Append("  ").Append(Shown(path));
            // The same checks the commit runs: a file it would refuse (a secret, a folder, a link) is never read into the card.
            var check = await GitCommitTool.CheckPathAsync(repo, path, head, ct);
            if (check.Problem is not null) { text.Append("  (will be refused: ").Append(check.Problem).Append(")\n"); continue; }

            var full = repo.Workspace.Resolve(repo.Prefix + path, out _)!;
            var exists = File.Exists(full);
            // Compared with the last commit when it has the file; otherwise everything on disk is new.
            var (counts, body) = check.InHead && (check.InIndex || !exists) ? await AgainstHeadAsync(repo, path, head!, ct)
                : exists ? await WholeFileAsync(full, ct) : ("+0 -0", "");
            text.Append("  ").Append(counts).Append(!exists ? " (deleted)" : check.InHead ? "" : " (new)").Append('\n');
            if (body.Length > 0) diffs.Append("\n--- ").Append(Shown(path)).Append('\n').Append(Clip(OutputRedactor.Redact(body), share)).Append('\n'); // masked first, so a cut never splits a secret
        }
        return text.Append(diffs).ToString().TrimEnd('\n');
    }

    private static async Task<(string Counts, string Body)> AgainstHeadAsync(GitRepo repo, string path, string head, CancellationToken ct)
    {
        var diff = await repo.RunAsync(["diff", "--numstat", "--patch", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--ignore-submodules=all", head, "--", path], ct);
        if (!diff.Ok) throw new GitRefusal("git_failed");
        var stat = diff.Stdout.Split('\n', 2)[0].Split('\t'); // added, removed, name; "-" for a binary file
        var counts = stat.Length < 3 ? "+0 -0" : stat[0] == "-" ? "binary" : $"+{stat[0]} -{stat[1]}";
        var hunk = diff.Stdout.IndexOf("\n@@", StringComparison.Ordinal); // the header lines say nothing the list does not
        return (counts, hunk < 0 ? "" : diff.Stdout[(hunk + 1)..].TrimEnd('\n'));
    }

    private static async Task<(string Counts, string Body)> WholeFileAsync(string full, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(full, ct);
        if (bytes.Contains((byte)0)) return ("binary", "");
        var lines = Encoding.UTF8.GetString(bytes).Split('\n').ToList();
        if (lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return ($"+{lines.Count} -0", string.Join('\n', lines.Select(l => "+" + l.TrimEnd('\r'))));
    }

    private static string Clip(string body, int max)
    {
        if (body.Length <= max) return body;
        var end = body.LastIndexOf('\n', max);
        return body[..(end > 0 ? end : max)] + "\n… (clipped)";
    }

    // A name is one line of the card: a line break in it must not be able to add lines of its own.
    private static string Shown(string name) => OutputRedactor.Redact(new string(name.Select(c => char.IsControl(c) ? '?' : c).ToArray()));
}
