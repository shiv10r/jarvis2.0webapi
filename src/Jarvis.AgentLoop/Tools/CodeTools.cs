using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// code.test (tier T3: Owner mode, PIN, desktop only; switched off unless Jarvis:EnableCodeTools is true): run the project's own test command inside the workspace. There is NO free-form shell: the model picks one of three fixed
/// commands (<c>dotnet test</c>, <c>npm test</c>, <c>node --test</c>) and optionally a folder inside the workspace jail; nothing it writes is ever
/// put on a command line. The policy makes every T2 call wait for a human approval, so a test run only starts after the PIN approval.
/// HONEST LIMIT: this is not a sandbox. A repository's test scripts run as the owner, which is exactly why each run needs approval. What it does do:
/// a minimal environment (no API keys or tokens reach the child), a hard time limit, a capped output, the whole process tree killed on timeout or stop.
/// </summary>
public static class CodeTools
{
    public const int MaxOutputChars = 6_000;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    /// <param name="guard">When given (the API always gives one), a run starts only if the project files still match the plan the person approved.</param>
    public static IReadOnlyList<IAgentTool> Create(Workspace ws, TimeSpan? timeout = null, PlanGuard? guard = null) => [new CodeTest(ws, timeout ?? DefaultTimeout, guard)];

    // The fixed argument lists. On Windows npm is a .cmd file, so it goes through cmd.exe with fixed words only.
    private static readonly Dictionary<string, string[]> Commands = new(StringComparer.Ordinal)
    {
        ["dotnet_test"] = ["dotnet", "test", "--nologo"],
        ["npm_test"] = OperatingSystem.IsWindows() ? ["cmd.exe", "/d", "/c", "npm", "test"] : ["npm", "test"],
        ["node_test"] = ["node", "--test"],
    };

    // Only these variables reach the child. Anything else (keys, tokens, connection strings) is left out on purpose.
    private static readonly string[] EnvAllowList =
    [
        "PATH", "PATHEXT", "SystemRoot", "SystemDrive", "windir", "ComSpec", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA",
        "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "ProgramW6432", "NUMBER_OF_PROCESSORS", "OS", "PROCESSOR_ARCHITECTURE", "LANG",
        "DOTNET_ROOT", "DOTNET_CLI_HOME", "NUGET_PACKAGES", "npm_config_cache",
    ];

    private sealed class CodeTest(Workspace ws, TimeSpan timeout, PlanGuard? guard) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("code.test",
            "Run the project's tests: kind is dotnet_test, npm_test or node_test; path is an optional folder inside the workspace. Not a sandbox: the project's own test scripts run on the owner's computer. Needs the owner's PIN every time.",
            """{"type":"object","properties":{"kind":{"type":"string","enum":["dotnet_test","npm_test","node_test"]},"path":{"type":"string"}},"required":["kind"]}""");
        public string Tier => "T3";

        public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
        {
            var kind = Str(args, "kind");
            if (kind is null || !Commands.TryGetValue(kind, out var argv)) return new(false, "kind_invalid");

            var dir = ws.Root;
            var rel = Str(args, "path");
            if (!string.IsNullOrWhiteSpace(rel) && rel != ".")
            {
                var full = ws.Resolve(rel, out var why);
                if (full is null) return new(false, why);
                if (!Directory.Exists(full)) return new(false, "not_a_directory");
                dir = full;
            }

            // The files the person was shown must still be the files that run (an edit after the approval, a new .npmrc, a changed script).
            if (guard is not null && !guard.Matches(args.GetRawText(), CodePlan.Hash(ws, args.GetRawText()))) return new(false, "plan_changed");

            if (!OperatingSystem.IsWindows()) return new(false, "isolation_failed"); // nothing is started where a run cannot be contained

            var psi = new ProcessStartInfo(argv[0])
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
            };
            foreach (var a in argv.Skip(1)) psi.ArgumentList.Add(a);
            psi.Environment.Clear();
            foreach (var name in EnvAllowList)
            {
                var v = Environment.GetEnvironmentVariable(name);
                if (v is not null) psi.Environment[name] = v;
            }
            psi.Environment["CI"] = "1";
            psi.Environment["NoDefaultCurrentDirectoryInExePath"] = "1"; // never run an executable planted in the workspace folder
            psi.Environment["DOTNET_NOLOGO"] = "1";
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

            using var proc = new Process { StartInfo = psi };
            using var job = KillOnCloseJob.TryCreate(); // closing it, on every path out of here, kills the whole tree on Windows
            try { proc.Start(); }
            catch (Win32Exception) { return new(false, "command_not_found"); }
            var jailed = job is not null && job.Add(proc);
            // No job object, no run: fail closed. Only Windows has one here; on Linux and macOS a detached child could outlive the run, so the tool refuses until real containment (cgroups or a container) exists.
            if (!jailed) { Kill(proc); return new(false, "isolation_failed"); }
            try
            {
            proc.StandardInput.Close(); // a test that waits for a keypress ends at once instead of hanging

            var output = new Tail(MaxOutputChars);
            var pumps = Task.WhenAll(Pump(proc.StandardOutput, output), Pump(proc.StandardError, output));
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            try
            {
                await proc.WaitForExitAsync(limit.Token);
                await pumps.WaitAsync(TimeSpan.FromSeconds(5)); // the pipes close with the process; never wait forever on a stray grandchild
            }
            catch (OperationCanceledException)
            {
                Kill(proc);
                if (ct.IsCancellationRequested) throw; // stopped by the person: the loop ends the run as cancelled
                return new(false, $"timed_out after {(int)timeout.TotalSeconds}s\n{output.Redacted()}");
            }
            catch (TimeoutException) { /* output pumps did not finish: report what we have */ }

            var ok = proc.ExitCode == 0;
            return new(ok, $"exit {proc.ExitCode}\n{output.Redacted()}");
            }
            finally { Kill(proc); } // belt and braces: the job object ending on dispose is what reaches detached grandchildren (Windows only, which is why other systems refuse to run)
        }

        private static string? Str(JsonElement args, string name) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        private static void Kill(Process p)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { /* already gone */ }
        }

        private static async Task Pump(StreamReader reader, Tail sink)
        {
            var buf = new char[1024];
            int n;
            while ((n = await reader.ReadAsync(buf)) > 0) sink.Add(buf, n);
        }
    }

    /// <summary>Keeps only the last N characters: a failing test prints its reason at the end, and a runaway output can never fill memory.</summary>
    private sealed class Tail(int max)
    {
        private readonly StringBuilder sb = new();
        private readonly object gate = new();
        public void Add(char[] buf, int n)
        {
            lock (gate)
            {
                sb.Append(buf, 0, n);
                if (sb.Length > max * 2)
                {
                    sb.Remove(0, sb.Length - max);
                    // The cut may sit inside "label=value" or inside a key: drop everything up to the next whitespace so a half secret never stays.
                    var window = Math.Min(sb.Length, 2048);
                    var stop = 0;
                    while (stop < window && !char.IsWhiteSpace(sb[stop])) stop++;
                    sb.Remove(0, Math.Min(sb.Length, stop < window ? stop + 1 : window));
                }
            }
        }
        /// <summary>Masks secrets in the WHOLE buffer first, then takes the last N characters (a secret cut at the edge can no longer slip through).</summary>
        public string Redacted()
        {
            string text;
            lock (gate) text = sb.ToString();
            text = OutputRedactor.Redact(text);
            if (text.Length <= max) return text;
            return "…" + text[^max..];
        }
    }
}
