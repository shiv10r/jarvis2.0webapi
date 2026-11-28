using System.Text.RegularExpressions;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

/// <summary>git.status and git.diff (T0). Fixed argument lists, hooks and external diff disabled.</summary>
public sealed partial class GitTools(ToolContext ctx)
{
    [GeneratedRegex(@"^[A-Za-z0-9._/~^@\-]{1,100}$")] private static partial Regex SafeRef();
    [GeneratedRegex(@"\[(?:ahead (\d+))?(?:, )?(?:behind (\d+))?\]")] private static partial Regex AheadBehind();

    private async Task<ProcessOutcome?> Git(IEnumerable<string> args, CancellationToken ct)
    {
        var exe = ExecutableResolver.Find("git", ctx.Options, ctx.Jail.Root);
        if (exe is null) return null;
        var all = ShellTools.GitPrefix(ctx.HooklessGitConfigDir()).Concat(args).ToList();
        return await ctx.Runner.RunAsync(new ProcessRequest(exe, all, ctx.Jail.Root,
            EnvScrubber.Build(ctx.Options, false), TimeSpan.FromSeconds(30)), ct);
    }

    public async Task<ToolResult> Status(CancellationToken ct)
    {
        var o = await Git(["status", "--porcelain=v1", "-b", "--no-renames"], ct);
        if (o is null) return ToolResult.Fail("tool_unavailable", "git is not installed.");
        if (o.ExitCode != 0) return ToolResult.Fail("conflict", "Not a git repository.");

        string branch = "", ahead = "0", behind = "0";
        var changes = new List<Dictionary<string, object?>>();
        foreach (var line in o.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var l = line.TrimEnd('\r');
            if (l.StartsWith("## "))
            {
                branch = l[3..].Split("...")[0].Split(' ')[0];
                var m = AheadBehind().Match(l);
                if (m.Success) { ahead = m.Groups[1].Success ? m.Groups[1].Value : "0"; behind = m.Groups[2].Success ? m.Groups[2].Value : "0"; }
                continue;
            }
            if (l.Length < 4) continue;
            var xy = l[..2];
            var state = xy == "??" ? "untracked" : xy.Contains('D') ? "deleted" : xy.Contains('A') ? "added" : "modified";
            if (changes.Count < 200) changes.Add(new() { ["path"] = l[3..].Trim('"'), ["state"] = state });
        }
        return ToolResult.Success(new()
        {
            ["branch"] = branch, ["base"] = null, ["ahead"] = int.Parse(ahead), ["behind"] = int.Parse(behind),
            ["clean"] = changes.Count == 0, ["changes"] = changes,
        });
    }

    public async Task<ToolResult> Diff(string callId, ToolArgs a, CancellationToken ct)
    {
        var path = a.Str("path");
        var staged = a.Bool("staged", false);
        var against = a.Str("against", 100, def: "HEAD")!;
        var maxBytes = a.Int("maxBytes", 40000, 1000, 200000);
        if (!SafeRef().IsMatch(against) || against.StartsWith('-')) return ToolResult.Fail("not_found", "Invalid ref.");
        string? rel = null;
        if (path is not null)
        {
            var (p, fail) = ctx.Guard(path, PathUse.Read);
            if (fail is not null) return fail;
            rel = p!.Relative;
        }

        List<string> Build(string extra)
        {
            var args = new List<string> { "diff", "--no-ext-diff", "--no-color", "--no-textconv" };
            if (extra.Length > 0) args.Add(extra);
            if (staged) args.Add("--cached");
            args.Add(against);
            args.Add("--");
            if (rel is not null && rel != ".") args.Add(rel);
            else args.Add(".");
            args.AddRange(CommandPolicy.GitSecretExclusions);
            return args;
        }

        var diff = await Git(Build(""), ct);
        if (diff is null) return ToolResult.Fail("tool_unavailable", "git is not installed.");
        if (diff.ExitCode != 0) return ToolResult.Fail("not_found", "Ref not found or not a git repository.");
        var stat = await Git(Build("--numstat"), ct);

        int files = 0, added = 0, removed = 0;
        foreach (var l in (stat?.Stdout ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = l.Split('\t');
            if (parts.Length < 3) continue;
            files++;
            if (int.TryParse(parts[0], out var ad)) added += ad;
            if (int.TryParse(parts[1], out var rm)) removed += rm;
        }
        var (safe, extraMasked) = ctx.Masker.Apply(diff.Stdout);
        var text = safe;
        var truncated = text.Length > maxBytes;
        if (truncated) text = text[..maxBytes];
        return ToolResult.Success(new()
        {
            ["diff"] = ToolResult.Wrap(callId, text), ["files"] = files, ["added"] = added, ["removed"] = removed,
        }, truncated, diff.SecretsMasked + extraMasked);
    }
}
