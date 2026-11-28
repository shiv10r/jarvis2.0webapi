using System.Text.RegularExpressions;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

/// <summary>shell.run and test.run (T1, network off). Output streams through the handler.</summary>
public sealed partial class ShellTools(ToolContext ctx)
{
    public static string[] GitPrefix(string hooksDir) =>
        ["--no-pager", "-c", "core.hooksPath=" + hooksDir, "-c", "core.fsmonitor=false", "-c", "core.pager=cat",
         "-c", "protocol.ext.allow=never", "-c", "diff.external="];

    public async Task<ToolResult> ShellRun(string callId, ToolArgs a, OutputHandler? output, CancellationToken ct)
    {
        var command = a.Str("command", 500, required: true);
        var cwdArg = a.Str("cwd", def: ".");
        var network = a.Bool("network", false);
        var timeout = a.Int("timeoutMs", 60000, 1000, 300000);
        var stdin = a.Str("stdin", 4000);
        if (network) return ToolResult.Fail("grant_invalid", "network:true is T2 and needs a grant; the lite runner has no network tools.");
        return await Execute(callId, command!, cwdArg, timeout, stdin, output, ct, false);
    }

    public async Task<ToolResult> TestRun(string callId, ToolArgs a, OutputHandler? output, CancellationToken ct)
    {
        var command = a.Str("command", 300);
        var filter = a.Str("filter", 200);
        var timeout = a.Int("timeoutMs", 120000, 1000, 600000);
        if (command is null) return ToolResult.Fail("conflict", "No test command given and none confirmed for this project.");
        if (filter is not null)
        {
            if (filter.Any(c => c is '"' or '\''))
                return ToolResult.Fail("blocked.command", "Quotes are not allowed in a filter.");
            var flag = command.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase) ? "--filter"
                : command.StartsWith("pytest", StringComparison.OrdinalIgnoreCase) ? "-k" : null;
            if (flag is not null) command += $" {flag} \"{filter}\"";
        }
        return await Execute(callId, command, ".", timeout, null, output, ct, true);
    }

    private async Task<ToolResult> Execute(string callId, string command, string? cwdArg, int timeoutMs, string? stdin,
        OutputHandler? output, CancellationToken ct, bool asTests)
    {
        var (cwd, fail) = ctx.Guard(cwdArg, PathUse.Meta);
        if (fail is not null) return fail;
        if (!Directory.Exists(cwd!.FullPath)) return ToolResult.Fail("not_found", "cwd not found.");
        var decision = ctx.Policy.Check(command);
        if (!decision.Ok) return ToolResult.Fail(decision.Code, decision.Message);

        var args = decision.Args.ToList();
        if (Path.GetFileNameWithoutExtension(decision.Exe).Equals("git", StringComparison.OrdinalIgnoreCase))
        {
            InjectGitSecretExclusions(args);
            args.InsertRange(0, GitPrefix(ctx.HooklessGitConfigDir()));
        }

        var outcome = await ctx.Runner.RunAsync(new ProcessRequest(
            decision.Exe, args, cwd.FullPath, EnvScrubber.Build(ctx.Options, false),
            TimeSpan.FromMilliseconds(timeoutMs), stdin, output), ct);

        var data = new Dictionary<string, object?>
        {
            ["exitCode"] = outcome.ExitCode,
            ["stdout"] = ToolResult.Wrap(callId, outcome.Stdout),
            ["stderr"] = ToolResult.Wrap(callId, outcome.Stderr),
            ["timedOut"] = outcome.TimedOut,
        };
        if (asTests) AddTestSummary(data, outcome);
        if (outcome.Cancelled) return ToolResult.Fail("cancelled", "Cancelled; process tree killed.", data);
        if (outcome.TimedOut) return ToolResult.Fail("timeout", "Timed out; process tree killed.", data, retryable: true);
        return ToolResult.Success(data, outcome.Truncated, outcome.SecretsMasked);
    }

    private static void InjectGitSecretExclusions(List<string> args)
    {
        if (args.Count == 0) return;
        var sub = args[0];
        if (sub is not ("diff" or "log" or "show")) return;
        if (args.Any(a => a.StartsWith(":(exclude)", StringComparison.Ordinal))) return;
        if (args.Any(IsSecretRevPathArg)) return;
        var sep = args.IndexOf("--");
        if (sep < 0) { args.Add("--"); args.Add("."); sep = args.Count - 2; }
        args.InsertRange(sep + 1, CommandPolicy.GitSecretExclusions);
    }

    private static bool IsSecretRevPathArg(string a)
    {
        var idx = a.IndexOf(':');
        if (idx <= 0 || idx == a.Length - 1 || a.StartsWith('-')) return false;
        var path = a[(idx + 1)..].Replace('\\', '/').TrimStart('/');
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(PathRules.IsSecretName);
    }

    private static void AddTestSummary(Dictionary<string, object?> data, ProcessOutcome o)
    {
        var s = TestOutputParser.Parse(o.Stdout + "\n" + o.Stderr);
        data["passed"] = s.Passed; data["failed"] = s.Failed; data["skipped"] = s.Skipped;
        data["failures"] = s.Failures.Take(20).Select(f => new Dictionary<string, object?>
            { ["name"] = f, ["file"] = null, ["message"] = null }).ToList();
        data["summary"] = $"{s.Passed} passed, {s.Failed} failed, {s.Skipped} skipped";
    }
}

public sealed record TestSummary(int Passed, int Failed, int Skipped, IReadOnlyList<string> Failures);

public static partial class TestOutputParser
{
    [GeneratedRegex(@"Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+)")] private static partial Regex Dotnet();
    [GeneratedRegex(@"(\d+) passed")] private static partial Regex PyPassed();
    [GeneratedRegex(@"(\d+) failed")] private static partial Regex PyFailed();
    [GeneratedRegex(@"(\d+) skipped")] private static partial Regex PySkipped();
    [GeneratedRegex(@"#\s*(pass|fail|skipped)\s+(\d+)")] private static partial Regex NodeTap();
    [GeneratedRegex(@"^\s*(?:Failed|FAILED)\s+(\S.*?)(?:\s+\[|\s+-\s|$)", RegexOptions.Multiline)] private static partial Regex FailLine();

    public static TestSummary Parse(string text)
    {
        int p = 0, f = 0, s = 0;
        var d = Dotnet().Match(text);
        if (d.Success) { f = int.Parse(d.Groups[1].Value); p = int.Parse(d.Groups[2].Value); s = int.Parse(d.Groups[3].Value); }
        else if (NodeTap().IsMatch(text))
        {
            foreach (Match m in NodeTap().Matches(text))
            {
                var n = int.Parse(m.Groups[2].Value);
                if (m.Groups[1].Value == "pass") p = n; else if (m.Groups[1].Value == "fail") f = n; else s = n;
            }
        }
        else
        {
            p = Last(PyPassed(), text); f = Last(PyFailed(), text); s = Last(PySkipped(), text);
        }
        var failures = FailLine().Matches(text).Select(m => m.Groups[1].Value.Trim()).Where(n => n.Length > 0).Distinct().ToList();
        return new TestSummary(p, f, s, failures);
    }

    private static int Last(Regex re, string text)
    {
        var ms = re.Matches(text);
        return ms.Count == 0 ? 0 : int.Parse(ms[^1].Groups[1].Value);
    }
}
