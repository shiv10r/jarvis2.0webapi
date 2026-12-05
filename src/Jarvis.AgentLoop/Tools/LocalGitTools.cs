using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Local git for the agent: git.status, git.diff, git.log (T0) and git.commit (T2). There is no push, pull, fetch, remote, reset, checkout
/// or config tool, and no way to pass git options. Switched off unless Jarvis:EnableGitTools is true. Secret files are never shown or
/// committed, and everything that comes out of the repository is redacted. See <see cref="GitRepo"/> for what makes a repository refused.
/// </summary>
public static partial class LocalGitTools
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <param name="guard">When given (the API always gives one), a commit runs only if the branch and files still match the plan the person approved.</param>
    public static IReadOnlyList<IAgentTool> Create(Workspace ws, TimeSpan? timeout = null, PlanGuard? guard = null)
    {
        var limit = timeout ?? DefaultTimeout;
        return [new GitStatus(ws, limit), new GitDiff(ws, limit), new GitLog(ws, limit), new GitCommitTool(ws, limit, guard)];
    }

    private sealed partial class GitStatus(Workspace ws, TimeSpan limit) : GitTool(ws, limit)
    {
        private const int MaxChanges = 200;

        public override ToolSpec Spec { get; } = new("git.status", "Show the branch and changed files of a git repository. repo is an optional folder inside the workspace.",
            """{"type":"object","properties":{"repo":{"type":"string"}}}""");
        public override string Tier => "T0";

        [GeneratedRegex(@"\[(?:ahead (\d{1,9}))?(?:, )?(?:behind (\d{1,9}))?\]$", RegexOptions.NonBacktracking)] private static partial Regex AheadBehind();

        protected override async Task<ToolResult> ExecuteAsync(GitRepo repo, JsonElement args, CancellationToken ct)
        {
            var status = await repo.RunAsync(["status", "--porcelain=v1", "-z", "-b", "--untracked-files=all", "--no-renames", "--ignore-submodules=all"], ct);
            if (!status.Ok) return new(false, "git_failed");
            var head = await repo.RunAsync(["symbolic-ref", "--short", "-q", "HEAD"], ct);
            var changes = new List<object>();
            int ahead = 0, behind = 0, hidden = 0, total = 0;
            foreach (var entry in status.Entries())
            {
                if (entry.StartsWith("## ", StringComparison.Ordinal))
                {
                    var m = AheadBehind().Match(entry);
                    if (m.Groups[1].Success) ahead = int.Parse(m.Groups[1].Value);
                    if (m.Groups[2].Success) behind = int.Parse(m.Groups[2].Value);
                    continue;
                }
                if (entry.Length < 4) continue;
                total++;
                var (xy, path) = (entry[..2], entry[3..]);
                if (!repo.IsVisible(path)) { hidden++; continue; }
                var state = xy == "??" ? "untracked" : xy.Contains('D') ? "deleted" : xy.Contains('A') ? "added" : "modified";
                if (changes.Count < MaxChanges) changes.Add(new { path = OutputRedactor.Redact(path), state });
            }
            return Json(new
            {
                branch = head.Ok ? OutputRedactor.Redact(head.Stdout.Trim()) : "(detached)", @base = (string?)null, ahead, behind,
                clean = total == 0, hidden, truncated = status.Truncated || total - hidden > changes.Count, changes,
            });
        }
    }

    private sealed partial class GitDiff(Workspace ws, TimeSpan limit) : GitTool(ws, limit)
    {
        private const int MaxFiles = 200;
        private const int MaxPathChars = 20_000; // stays well under the operating system's command line limit
        private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904"; // git's well-known id of a tree with nothing in it (SHA-1 repositories)

        public override ToolSpec Spec { get; } = new("git.diff",
            "Show what changed in a git repository: against is a commit or branch (default HEAD), staged compares only what is staged, path limits it to one file or folder.",
            """{"type":"object","properties":{"repo":{"type":"string"},"path":{"type":"string","maxLength":400},"staged":{"type":"boolean"},"against":{"type":"string","maxLength":100},"maxBytes":{"type":"integer","minimum":1000,"maximum":200000}}}""");
        public override string Tier => "T0";

        [GeneratedRegex(@"^[A-Za-z0-9._/~^-]{1,100}$", RegexOptions.NonBacktracking)] private static partial Regex SafeRef();

        protected override async Task<ToolResult> ExecuteAsync(GitRepo repo, JsonElement args, CancellationToken ct)
        {
            var against = Str(args, "against") ?? "HEAD";
            if (!SafeRef().IsMatch(against) || against.StartsWith('-') || against.Contains("..")) return new(false, "ref_invalid");
            var rev = await repo.RunAsync(["rev-parse", "--verify", "--quiet", "--end-of-options", against + "^{commit}"], ct);
            var baseId = rev.Stdout.Trim();
            if (!rev.Ok)
            {
                // Before the first commit there is no HEAD: compare with the empty tree, so everything counts as new.
                if (against != "HEAD" || (await repo.RunAsync(["rev-parse", "--verify", "--quiet", "HEAD"], ct)).Ok) return new(false, "not_found");
                baseId = EmptyTree;
            }

            var path = Str(args, "path")?.Replace('\\', '/');
            if (path is "" or ".") path = null;
            if (path is not null && repo.Workspace.Resolve(repo.Prefix + path, out var why) is null) return new(false, why);

            var common = new List<string> { "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--ignore-submodules=all" };
            if (args.TryGetProperty("staged", out var s) && s.ValueKind == JsonValueKind.True) common.Add("--cached");
            common.Add(baseId);

            // Names first, then the text of only the files that may be shown.
            var names = await repo.RunAsync(["diff", "--name-only", "-z", .. common, "--", .. path is null ? Array.Empty<string>() : [path]], ct);
            if (!names.Ok) return new(false, "git_failed");
            var all = names.Entries();
            var hidden = all.Where(n => !repo.IsVisible(n)).ToList();
            // A visible name that is also the folder of a hidden one would drag the hidden file into the diff.
            var visible = all.Where(n => repo.IsVisible(n) && !hidden.Any(h => h.StartsWith(n + "/", StringComparison.OrdinalIgnoreCase))).ToList();
            var chosen = new List<string>();
            var length = 0;
            foreach (var n in visible.Take(MaxFiles))
            {
                if ((length += n.Length + 3) > MaxPathChars) break;
                chosen.Add(n);
            }

            var text = "";
            int added = 0, removed = 0;
            var truncated = names.Truncated || chosen.Count < visible.Count;
            if (chosen.Count > 0) // with no names git would show everything
            {
                var diff = await repo.RunAsync(["diff", "--src-prefix=a/", "--dst-prefix=b/", .. common, "--", .. chosen], ct);
                var stat = await repo.RunAsync(["diff", "--numstat", .. common, "--", .. chosen], ct);
                if (!diff.Ok || !stat.Ok) return new(false, "git_failed");
                foreach (var line in stat.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split('\t');
                    if (parts.Length < 3) continue;
                    if (int.TryParse(parts[0], out var plus)) added += plus;
                    if (int.TryParse(parts[1], out var minus)) removed += minus;
                }
                text = OutputRedactor.Redact(diff.Stdout); // the whole text first, so a cut can never split a secret
                var max = args.TryGetProperty("maxBytes", out var mb) && mb.TryGetInt32(out var v) ? Math.Clamp(v, 1000, 200_000) : 40_000;
                truncated |= diff.Truncated || text.Length > max;
                if (text.Length > max) text = text[..max];
            }
            // The numbers come before the text, so they survive when the agent loop shortens a long result.
            return Json(new { files = chosen.Count, added, removed, hidden = hidden.Count, truncated, diff = text });
        }
    }

    private sealed class GitLog(Workspace ws, TimeSpan limit) : GitTool(ws, limit)
    {
        public override ToolSpec Spec { get; } = new("git.log", "Show recent commits of a git repository (max 1 to 50, default 10).",
            """{"type":"object","properties":{"repo":{"type":"string"},"max":{"type":"integer","minimum":1,"maximum":50}}}""");
        public override string Tier => "T0";

        protected override async Task<ToolResult> ExecuteAsync(GitRepo repo, JsonElement args, CancellationToken ct)
        {
            var max = args.TryGetProperty("max", out var m) && m.TryGetInt32(out var v) ? Math.Clamp(v, 1, 50) : 10;
            if (!(await repo.RunAsync(["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], ct)).Ok) return Json(new { commits = Array.Empty<object>() });
            // No patches and no author addresses.
            var log = await repo.RunAsync(["log", "-z", "--no-show-signature", "--no-color", "--no-decorate", "--no-ext-diff", "--no-textconv",
                "-n", max.ToString(), "--date=iso-strict", "--format=%h%x1f%ad%x1f%an%x1f%s"], ct);
            if (!log.Ok) return new(false, "git_failed");
            var commits = log.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('\u001f', 4)).Where(p => p.Length == 4)
                .Select(p => new { commit = p[0], date = p[1], author = Short(p[2]), message = Short(p[3]) }).ToList();
            return Json(new { commits });
        }

        private static string Short(string s)
        {
            var clean = OutputRedactor.Redact(s);
            return clean.Length > 200 ? clean[..200] : clean;
        }
    }

    internal abstract class GitTool(Workspace ws, TimeSpan limit) : IAgentTool
    {
        private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public abstract ToolSpec Spec { get; }
        public abstract string Tier { get; }

        public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            if (args.ValueKind != JsonValueKind.Object) return new(false, "arguments_invalid");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(limit); // one limit for everything this call does
            try
            {
                using var git = new GitProcess(ws);
                var repo = await GitRepo.OpenAsync(git, ws, Str(args, "repo"), deadline.Token);
                return await ExecuteAsync(repo, args, deadline.Token);
            }
            catch (GitRefusal e) { return new(false, e.Message); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(false, "timed_out"); }
        }

        protected abstract Task<ToolResult> ExecuteAsync(GitRepo repo, JsonElement args, CancellationToken ct);

        protected static string? Str(JsonElement args, string name) =>
            args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        protected static ToolResult Json(object data) => new(true, JsonSerializer.Serialize(data, Readable));
    }
}
