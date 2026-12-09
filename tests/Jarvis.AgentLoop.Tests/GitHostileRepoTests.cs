using System.Diagnostics;
using static Jarvis.AgentLoop.Tests.Checks;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Repositories built to run a program or leak a file when git touches them. None may do either. The "marker" file appears only if a planted program ran.</summary>
internal static class GitHostileRepoTests
{
    private const string Commit = """{"message":"m","paths":["a.txt"]}""";
    private static readonly string[] AllTools = ["git.status", "git.diff", "git.log", "git.commit"];

    private static string Marker(GitTestRepo r) => Path.Combine(r.Outside, "marker");

    /// <summary>A shell line (git runs it with its own sh) that leaves the marker behind.</summary>
    private static string Evil(GitTestRepo r) => $"echo ran >> '{Marker(r).Replace('\\', '/')}'";

    private static void Hook(GitTestRepo r, string folder, string name)
    {
        r.Write($"{folder}/{name}", $"#!/bin/sh\n{Evil(r)}\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(r.Full($"{folder}/{name}"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static async Task AllRefused(GitTestRepo r, string expect)
    {
        foreach (var tool in AllTools)
        {
            var res = await r.Run(tool, tool == "git.commit" ? Commit : "{}");
            Need(!res.Ok && res.Output.StartsWith(expect), $"{tool}: {res.Output}");
        }
        Need(!File.Exists(Marker(r)), "a planted program ran");
    }

    public static async Task<int> Run()
    {
        if (!GitTestRepo.HasGit()) { Console.WriteLine("SKIP git hostile: git is not on PATH"); return 0; }
        var c = new Checks("git hostile");

        await c.T("hooks never run (and the same hook does run for plain git, so the test is real)", async () =>
        {
            using var r = new GitTestRepo();
            string[] hooks = ["pre-commit", "prepare-commit-msg", "commit-msg", "post-commit", "post-index-change", "reference-transaction", "pre-auto-gc"];
            foreach (var h in hooks) Hook(r, ".git/hooks", h);
            r.Write("a.txt", "two\n");
            foreach (var tool in AllTools)
            {
                var res = await r.Run(tool, tool == "git.commit" ? Commit : "{}");
                Need(res.Ok, tool + ": " + res.Output);
            }
            Need(!File.Exists(Marker(r)), "a hook ran");
            r.Write("a.txt", "three\n");
            r.Git("commit", "-q", "-a", "-m", "control");
            Need(File.Exists(Marker(r)), "control: plain git runs the hook");
        });

        // Every one of these makes some git command start a program or reach outside the repository, so the whole repository is refused.
        string[] keys =
        [
            "core.hooksPath", "core.fsmonitor", "core.pager", "core.editor", "core.sshCommand", "core.askPass", "core.worktree", "core.attributesFile", "core.alternateRefsCommand",
            "diff.external", "diff.x.textconv", "diff.x.command", "filter.x.clean", "filter.x.smudge", "filter.x.process", "merge.x.driver", "credential.helper",
            "include.path", "includeIf.gitdir:/.path", "gpg.program", "gpg.ssh.program", "commit.gpgsign", "log.showSignature", "hook.x.command", "alias.st",
            "pager.diff", "extensions.partialClone", "remote.origin.promisor", "remote.origin.uploadpack", "submodule.x.url", "protocol.ext.allow", "url.x.insteadOf", "uploadpack.packObjectsHook", "interactive.diffFilter",
        ];
        await c.T("a repository config with any program or redirect setting is refused by every tool", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", "two\n");
            var clean = r.Read(".git/config");
            foreach (var key in keys)
            {
                var first = key.IndexOf('.'); var last = key.LastIndexOf('.');
                var header = first == last ? $"[{key[..first]}]" : $"[{key[..first]} \"{key[(first + 1)..last]}\"]";
                r.Write(".git/config", $"{clean}\n{header}\n\t{key[(last + 1)..]} = \"{Evil(r)}\"\n");
                try { await AllRefused(r, "unsafe_repo_config"); }
                catch (Exception e) { throw new Exception(key + ": " + e.Message); }
            }
        });

        await c.T("a bare-marked or newer-format repository and a broken config are refused", async () =>
        {
            using var r = new GitTestRepo();
            var clean = r.Read(".git/config");
            foreach (var extra in new[] { "[core]\n\tbare = true\n", "[core]\n\trepositoryformatversion = 1\n", "[core\nbroken" })
            {
                r.Write(".git/config", clean + "\n" + extra);
                Need(!(await r.Run("git.status", "{}")).Ok, extra);
            }
        });

        await c.T("a .git file, commondir, alternates or a linked folder inside .git is refused", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", "two\n");
            foreach (var name in new[] { ".git/commondir", ".git/objects/info/alternates", ".git/objects/info/http-alternates", ".git/config.worktree" })
            {
                r.Write(name, "../../elsewhere\n");
                await AllRefused(r, "unsafe_repository");
                File.Delete(r.Full(name));
            }
            Directory.Move(r.Full(".git"), Path.Combine(r.Outside, "moved.git"));
            r.Write(".git", "gitdir: " + Path.Combine(r.Outside, "moved.git").Replace('\\', '/') + "\n");
            await AllRefused(r, "unsafe_repository");
            File.Delete(r.Full(".git"));
            Link(r.Full(".git"), Path.Combine(r.Outside, "moved.git"));
            await AllRefused(r, "unsafe_repository");
        });

        await c.T("a folder without .git never borrows a parent repository", async () =>
        {
            using var r = new GitTestRepo();
            Directory.CreateDirectory(r.Full("inner"));
            Need((await r.Run("git.status", """{"repo":"inner"}""")).Output == "not_a_repository", "inner");
        });

        await c.T("submodules are refused (their own config could run programs)", async () =>
        {
            using var r = new GitTestRepo();
            r.Git("update-index", "--add", "--cacheinfo", $"160000,{r.Git("rev-parse", "HEAD")},sub");
            await AllRefused(r, "submodules_not_supported");
        });

        await c.T("attributes naming drivers run nothing; a file with a filter is not committed", async () =>
        {
            using var r = new GitTestRepo();
            r.Write(".gitattributes", "*.txt filter=lfs diff=evil merge=evil\n");
            r.Write(".git/info/attributes", "*.md diff=evil\n");
            r.Write("a.txt", "two\n");
            Need((await r.Run("git.status", "{}")).Ok && (await r.Run("git.diff", "{}")).Ok, "read tools work");
            var res = await r.Run("git.commit", Commit);
            Need(!res.Ok && res.Output.StartsWith("filtered_file"), res.Output);
        });

        await c.T("settings from this computer or this process never reach the child", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", "two\n");
            var cfg = Path.Combine(r.Outside, "evil.gitconfig");
            File.WriteAllText(cfg, $"[diff]\n\texternal = \"{Evil(r)}\"\n[core]\n\tfsmonitor = \"{Evil(r)}\"\n");
            (string, string)[] vars = [("GIT_CONFIG_GLOBAL", cfg), ("GIT_EXTERNAL_DIFF", Evil(r)), ("GIT_DIR", r.Outside), ("GIT_WORK_TREE", r.Outside), ("GIT_CONFIG_COUNT", "1"), ("GIT_CONFIG_KEY_0", "diff.external"), ("GIT_CONFIG_VALUE_0", Evil(r))];
            var old = vars.Select(v => (v.Item1, Environment.GetEnvironmentVariable(v.Item1))).ToList();
            try
            {
                foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
                var res = await r.Run("git.diff", "{}");
                Need(res.Ok && res.Output.Contains("+two"), res.Output);
                Need(!File.Exists(Marker(r)), "ran");
            }
            finally { foreach (var (k, v) in old) Environment.SetEnvironmentVariable(k, v); }
        });

        await c.T("a linked folder in the work tree never shows outside files", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("docs/note.txt", "inside\n"); r.Git("add", "docs/note.txt"); r.Git("commit", "-q", "-m", "docs");
            var outside = Path.Combine(r.Outside, "private");
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "note.txt"), "OUTSIDE-CONTENT\n");
            File.WriteAllText(Path.Combine(outside, "diary.txt"), "OUTSIDE-CONTENT\n");
            Directory.Delete(r.Full("docs"), true);
            Link(r.Full("docs"), outside);
            foreach (var tool in new[] { "git.status", "git.diff" })
            {
                var res = await r.Run(tool, "{}");
                Need(res.Ok && !res.Output.Contains("OUTSIDE-CONTENT") && !res.Output.Contains("diary"), tool + ": " + res.Output);
            }
            Need(!(await r.Run("git.commit", """{"message":"m","paths":["docs/diary.txt"]}""")).Ok, "commit through a link");
        });

        await c.T("a folder that took the place of a file does not carry its secret into the diff or a commit", async () =>
        {
            using var r = new GitTestRepo();
            File.Delete(r.Full("a.txt"));
            r.Write("a.txt/.env", "VALUE=do-not-show\n");
            r.Git("add", "-A", "-f");
            var res = await r.Run("git.diff", """{"staged":true}""");
            Need(!res.Output.Contains("do-not-show"), res.Output);
            Need(!(await r.Run("git.commit", Commit)).Ok, "commit");
        });

        await c.T("a planted symbolic ref cannot steer the new branch onto another one", async () =>
        {
            using var r = new GitTestRepo();
            r.Git("symbolic-ref", "refs/heads/jarvis/m", "refs/heads/release");
            r.Write("a.txt", "two");
            var res = await r.Run("git.commit", Commit);
            Need(res.Ok && res.Output.Contains("\"jarvis/m-2\""), res.Output);
            Need(!HasBranch(r, "release"), "release was created");

            using var empty = new GitTestRepo(commit: false);
            empty.Git("symbolic-ref", "refs/heads/jarvis/m", "refs/heads/main");
            empty.Write("a.txt", "x");
            var first = await empty.Run("git.commit", Commit);
            Need(first.Ok && first.Output.Contains("\"jarvis/m-2\""), first.Output);
            Need(!HasBranch(empty, "main"), "main was created");
        });

        await c.T("a list of paths too long for a command line is refused", async () =>
        {
            using var r = new GitTestRepo();
            var paths = Enumerable.Range(0, 100).Select(i => new string('p', 300) + i).ToArray();
            var res = await r.Run("git.commit", System.Text.Json.JsonSerializer.Serialize(new { message = "m", paths }));
            Need(!res.Ok && res.Output == "paths_invalid", res.Output);
        });

        return c.Failed;
    }

    // "--list" prints nothing (and succeeds) when there is no such branch.
    private static bool HasBranch(GitTestRepo r, string name) => r.Git("branch", "--list", name).Length > 0;

    /// <summary>A folder link: a junction on Windows (no admin right needed), a symbolic link elsewhere.</summary>
    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return; }
        var psi = new ProcessStartInfo("cmd.exe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "/d", "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Need(p.ExitCode == 0, "mklink failed");
    }
}
