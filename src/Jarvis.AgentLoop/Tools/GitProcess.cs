using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Jarvis.AgentLoop.Tools;

internal sealed record GitOutput(int ExitCode, string Stdout, bool Truncated)
{
    public bool Ok => ExitCode == 0;
    /// <summary>The entries of a NUL-separated listing. A cut-off last entry is dropped.</summary>
    public IReadOnlyList<string> Entries()
    {
        var parts = Stdout.Split('\0').ToList();
        parts.RemoveAt(parts.Count - 1); // empty after the final NUL, or the cut-off piece
        return parts;
    }
}

/// <summary>A git call that was refused or failed. Only the short code reaches the model, never git's own error text (it can hold paths).</summary>
internal sealed class GitRefusal(string code) : Exception(code);

/// <summary>
/// Runs git against a repository that is assumed hostile. No shell, argument arrays only. The child gets a minimal environment, an empty
/// private HOME and global config, no system config, no hooks, no fsmonitor, no pager, no prompts, no credential helper and no network
/// protocol. One time limit covers the whole tool call; output is capped.
/// </summary>
internal sealed class GitProcess : IDisposable
{
    public const int DefaultCap = 400_000;

    private readonly string exe;
    private readonly string workspaceRoot;
    private readonly string home = Path.Combine(Path.GetTempPath(), "jarvis-git-" + Guid.NewGuid().ToString("N"));

    public GitProcess(Workspace ws)
    {
        workspaceRoot = ws.Root;
        exe = FindGit(ws) ?? throw new GitRefusal("git_not_found");
        Directory.CreateDirectory(Path.Combine(home, "hooks")); // stays empty: this is the only place git may look for hooks
        File.WriteAllText(EmptyFile, "");
    }

    private string EmptyFile => Path.Combine(home, "empty");

    /// <summary>A file in the private folder, for text that should not go on the command line.</summary>
    public string PrivateFile(string name, string content)
    {
        var path = Path.Combine(home, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    /// <summary>Reads one config file with includes switched off. This runs nothing named inside it.</summary>
    public Task<GitOutput> ReadConfigAsync(string configFile, CancellationToken ct) =>
        StartAsync(home, ["--no-pager", "config", "--file", configFile, "--no-includes", "--list", "-z"], DefaultCap, ct);

    /// <summary>Runs one git command in a repository that has already passed <see cref="GitRepo.OpenAsync"/>.</summary>
    public Task<GitOutput> RunAsync(string workTree, IEnumerable<(string Key, string Value)> extra, IEnumerable<string> args, CancellationToken ct, int cap = DefaultCap)
    {
        var all = new List<string> { "--no-pager", "--no-replace-objects", "--git-dir=" + Path.Combine(workTree, ".git"), "--work-tree=" + workTree };
        (string, string)[] fixedSettings =
        [
            ("core.hooksPath", Path.Combine(home, "hooks")), ("core.fsmonitor", "false"), ("core.untrackedCache", "false"),
            ("core.attributesFile", EmptyFile), ("core.excludesFile", EmptyFile), ("core.quotePath", "false"),
            ("core.protectNTFS", "true"), ("core.protectHFS", "true"), ("credential.helper", ""), ("protocol.allow", "never"),
            ("gc.auto", "0"), ("maintenance.auto", "false"), ("commit.gpgSign", "false"), ("log.showSignature", "false"),
            ("submodule.recurse", "false"), ("diff.ignoreSubmodules", "all"),
        ];
        foreach (var (key, value) in fixedSettings.Concat(extra)) { all.Add("-c"); all.Add(key + "=" + value); }
        all.AddRange(args);
        return StartAsync(workTree, all, cap, ct);
    }

    private async Task<GitOutput> StartAsync(string cwd, IReadOnlyList<string> args, int cap, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var utf8 = new UTF8Encoding(false);
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        SetEnvironment(psi);

        using var proc = new Process { StartInfo = psi };
        using var job = KillOnCloseJob.TryCreate(); // on Windows anything git started dies with this call
        try { proc.Start(); }
        catch (Win32Exception) { throw new GitRefusal("git_not_found"); }
        try
        {
            if (OperatingSystem.IsWindows() && (job is null || !job.Add(proc)) && !proc.HasExited) throw new GitRefusal("isolation_failed");
            proc.StandardInput.Close();
            var output = new StringBuilder();
            var truncated = false;
            var pumps = Task.WhenAll(Pump(proc.StandardOutput, output, cap, () => truncated = true), Pump(proc.StandardError, null, 0, () => { }));
            await proc.WaitForExitAsync(ct);
            await pumps.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return new GitOutput(proc.ExitCode, output.ToString(), truncated);
        }
        catch (TimeoutException) { throw new GitRefusal("timed_out"); }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* already gone */ }
        }
    }

    // Reads to the end even past the cap, so the child never blocks on a full pipe.
    private static async Task Pump(StreamReader reader, StringBuilder? sink, int cap, Action overflow)
    {
        var buf = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buf)) > 0)
        {
            if (sink is null) continue;
            var take = Math.Min(n, cap - sink.Length);
            sink.Append(buf, 0, take);
            if (take < n) overflow();
        }
    }

    // Built from nothing: no GIT_* variable, key or token of this process is inherited.
    private void SetEnvironment(ProcessStartInfo psi)
    {
        psi.Environment.Clear();
        foreach (var name in new[] { "SystemRoot", "SystemDrive", "windir" })
            if (Environment.GetEnvironmentVariable(name) is { } v) psi.Environment[name] = v;
        psi.Environment["PATH"] = string.Join(Path.PathSeparator, SafePath(workspaceRoot));
        foreach (var name in new[] { "HOME", "USERPROFILE", "XDG_CONFIG_HOME", "TEMP", "TMP", "TMPDIR" }) psi.Environment[name] = home;
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_SYSTEM"] = EmptyFile;
        psi.Environment["GIT_CONFIG_GLOBAL"] = EmptyFile;
        psi.Environment["GIT_ATTR_NOSYSTEM"] = "1";
        psi.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(home)!;
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_ALLOW_PROTOCOL"] = "none";
        psi.Environment["GIT_NO_LAZY_FETCH"] = "1";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_LITERAL_PATHSPECS"] = "1"; // a listed path is a name, never a pattern
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment["LC_ALL"] = "C";
        psi.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
    }

    private static IEnumerable<string> SafePath(string workspaceRoot)
    {
        var ws = new Workspace(workspaceRoot);
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(d => Path.IsPathFullyQualified(d) && !ws.IsInside(Path.TrimEndingDirectorySeparator(Path.GetFullPath(d))));
    }

    // Resolved here, to a full path outside the workspace: a "git" planted in the repository is never picked up.
    private static string? FindGit(Workspace ws) =>
        SafePath(ws.Root).Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "git.exe" : "git")).FirstOrDefault(File.Exists);

    public void Dispose()
    {
        try { Directory.Delete(home, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* an empty temp folder left behind is harmless */ }
    }
}
