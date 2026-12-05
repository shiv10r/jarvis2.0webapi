using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using static Jarvis.AgentLoop.Tests.Checks;

namespace Jarvis.AgentLoop.Tests;

/// <summary>git.status, git.diff, git.log, git.commit on honest repositories: what they show, what they commit and what they refuse. Needs git on PATH.</summary>
internal static class GitToolTests
{
    private static JsonElement Data(ToolResult r)
    {
        True(r.Ok, r.Output);
        return JsonDocument.Parse(r.Output).RootElement.Clone();
    }

    public static async Task<int> Run()
    {
        if (!GitTestRepo.HasGit()) { Console.WriteLine("SKIP git tools: git is not on PATH"); return 0; }
        var c = new Checks("git");

        await c.T("tiers: three read tools are T0 and run alone, git.commit is T2 and asks", () =>
        {
            using var r = new GitTestRepo();
            var tools = LocalGitTools.Create(r.Ws);
            True(string.Join(',', tools.Select(t => t.Spec.Name + ":" + t.Tier)) == "git.status:T0,git.diff:T0,git.log:T0,git.commit:T2", "names and tiers");
            var commit = tools[^1];
            True(DefaultPolicy.Decide(new Jarvis.Providers.ToolCall("git.commit", default), commit).Verdict == Verdict.NeedsApproval, "commit asks");
            foreach (var t in tools) JsonDocument.Parse(t.Spec.ParametersSchemaJson).Dispose();
            return Task.CompletedTask;
        });

        await c.T("status lists changed, new and deleted files; secret files never appear", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("b.txt", "gone"); r.Git("add", "b.txt"); r.Git("commit", "-q", "-m", "b");
            r.Write("a.txt", "two\n"); File.Delete(r.Full("b.txt")); r.Write("new file.txt", "n");
            r.Write(".env", "X=1"); r.Write("certs/server.pem", "x"); r.Write("credentials/list.txt", "x");
            var res = await r.Run("git.status", "{}");
            var d = Data(res);
            var changes = d.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("path").GetString() + "=" + x.GetProperty("state").GetString()).Order(StringComparer.Ordinal).ToList();
            True(string.Join('|', changes) == "a.txt=modified|b.txt=deleted|new file.txt=untracked", string.Join('|', changes));
            True(d.GetProperty("branch").GetString() == "main" && !d.GetProperty("clean").GetBoolean(), res.Output);
            True(!res.Output.Contains(".env") && !res.Output.Contains("server.pem") && !res.Output.Contains("list.txt"), res.Output);
        });

        await c.T("diff shows the change, staged and against a ref; secret files and key values are not shown", async () =>
        {
            using var r = new GitTestRepo();
            r.Write(".env", "SAFE_NAME=before\n"); r.Git("add", "-f", ".env"); r.Git("commit", "-q", "-m", "oops");
            r.Write(".env", "SAFE_NAME=hidden-value-123\n");
            r.Write("a.txt", "one\nfresh line\npassword=hunter2hunter2\n");
            var d = Data(await r.Run("git.diff", "{}"));
            var text = d.GetProperty("diff").GetString()!;
            True(text.Contains("+fresh line") && !text.Contains("hidden-value-123") && !text.Contains("SAFE_NAME") && !text.Contains("hunter2"), text);
            True(d.GetProperty("files").GetInt32() == 1 && d.GetProperty("added").GetInt32() == 2, d.ToString());
            True(Data(await r.Run("git.diff", """{"staged":true}""")).GetProperty("files").GetInt32() == 0, "nothing staged");
            var old = Data(await r.Run("git.diff", """{"against":"HEAD~1"}""")).GetProperty("diff").GetString()!;
            True(!old.Contains("SAFE_NAME"), old);
            foreach (var bad in new[] { "--output=x", "HEAD:.env", "main..HEAD", "-p", "nope" })
                True(!(await r.Run("git.diff", JsonSerializer.Serialize(new { against = bad }))).Ok, "ref " + bad);
            foreach (var bad in new[] { ".env", "../x", ":(glob)**", "C:/Windows" })
            {
                var res = await r.Run("git.diff", JsonSerializer.Serialize(new { path = bad }));
                True(!res.Output.Contains("hidden-value-123"), bad + ": " + res.Output);
            }
        });

        await c.T("diff output is capped", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", string.Concat(Enumerable.Range(0, 20_000).Select(i => $"line number {i}\n")));
            var d = Data(await r.Run("git.diff", """{"maxBytes":2000}"""));
            True(d.GetProperty("diff").GetString()!.Length <= 2000 && d.GetProperty("truncated").GetBoolean(), "capped");
        });

        await c.T("log shows recent commits without author addresses, capped by max, redacted", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", "2"); r.Git("commit", "-q", "-a", "-m", "second token=abcdef123456");
            var res = await r.Run("git.log", """{"max":1}""");
            var commits = Data(res).GetProperty("commits");
            True(commits.GetArrayLength() == 1 && commits[0].GetProperty("message").GetString()!.StartsWith("second"), res.Output);
            True(!res.Output.Contains("t@example.com") && !res.Output.Contains("abcdef123456"), res.Output);
        });

        await c.T("a repository in a subfolder works; folders outside the jail are refused", async () =>
        {
            using var r = new GitTestRepo("proj");
            r.Write("a.txt", "changed\n");
            True(Data(await r.Run("git.status", """{"repo":"proj"}""")).GetProperty("changes").GetArrayLength() == 1, "subfolder");
            True((await r.Run("git.status", "{}")).Output == "not_a_repository", "root has no repo");
            foreach (var bad in new[] { "..", "../ws", "proj/../..", "C:/", "proj/.git", "missing" })
                True(!(await r.Run("git.status", JsonSerializer.Serialize(new { repo = bad }))).Ok, bad);
        });

        await c.T("commit on main makes a new jarvis/ branch, takes only the listed files and leaves main alone", async () =>
        {
            using var r = new GitTestRepo();
            var mainSha = r.Git("rev-parse", "main");
            r.Write("a.txt", "two\n"); r.Write("new.txt", "n\n"); r.Write("other.txt", "o\n"); r.Write("staged.txt", "s\n");
            r.Git("add", "staged.txt");
            var d = Data(await r.Run("git.commit", """{"message":"Fix the Login Check!","paths":["a.txt","new.txt"]}"""));
            True(d.GetProperty("branch").GetString() == "jarvis/fix-the-login-check" && d.GetProperty("files").GetInt32() == 2, d.ToString());
            True(r.Git("symbolic-ref", "--short", "HEAD") == "jarvis/fix-the-login-check" && r.Git("rev-parse", "main") == mainSha, "main untouched");
            True(r.Git("show", "--name-only", "--format=", "HEAD").Replace("\r", "") == "a.txt\nnew.txt", "only the listed files");
            True(r.Git("status", "--porcelain").Contains("A  staged.txt") && r.Git("status", "--porcelain").Contains("?? other.txt"), "the rest is as it was");
        });

        await c.T("commit on a jarvis/ branch stays there; a deleted file can be committed", async () =>
        {
            using var r = new GitTestRepo();
            r.Git("symbolic-ref", "HEAD", "refs/heads/jarvis/work"); r.Git("update-ref", "refs/heads/jarvis/work", "main");
            File.Delete(r.Full("a.txt"));
            var d = Data(await r.Run("git.commit", """{"message":"remove a","paths":["a.txt"],"task":"ignored"}"""));
            True(d.GetProperty("branch").GetString() == "jarvis/work", d.ToString());
            True(r.Git("show", "--name-status", "--format=", "HEAD").StartsWith("D"), "deleted");
        });

        await c.T("an existing jarvis/ branch is never reused or moved", async () =>
        {
            using var r = new GitTestRepo();
            r.Git("update-ref", "refs/heads/jarvis/task", "main");
            var before = r.Git("rev-parse", "jarvis/task");
            r.Write("a.txt", "two\n");
            var d = Data(await r.Run("git.commit", """{"message":"m","paths":["a.txt"],"task":"task"}"""));
            True(d.GetProperty("branch").GetString() == "jarvis/task-2" && r.Git("rev-parse", "jarvis/task") == before, d.ToString());
        });

        await c.T("a first commit in an empty repository goes to a jarvis/ branch", async () =>
        {
            using var r = new GitTestRepo(commit: false);
            r.Write("x.txt", "x");
            var d = Data(await r.Run("git.commit", """{"message":"start","paths":["x.txt"]}"""));
            True(d.GetProperty("branch").GetString() == "jarvis/start", d.ToString());
        });

        await c.T("secret files, key material, folders, patterns and escapes are never committed; nothing changes on refusal", async () =>
        {
            using var r = new GitTestRepo();
            r.Write(".env", "A=1"); r.Write("deploy.key", "k"); r.Write("dir/x.txt", "x"); r.Write("ok.txt", "ok");
            r.Write("leak.txt", "-----BEGIN RSA PRIVATE KEY-----\nabc\n"); r.Write("a.txt", "two\n");
            File.WriteAllText(Path.Combine(r.Outside, "outside.txt"), "o");
            var head = r.Git("rev-parse", "HEAD");
            foreach (var bad in new[] { ".env", "deploy.key", "dir", ".", "*", "*.txt", ":(glob)**", "../outside.txt", ".git/config", "missing.txt", "leak.txt", "A.TXT", "-A" })
            {
                var res = await r.Run("git.commit", JsonSerializer.Serialize(new { message = "m", paths = new[] { "ok.txt", bad } }));
                True(!res.Ok, bad + " was accepted: " + res.Output);
            }
            foreach (var bad in new[] { """{"message":"m"}""", """{"message":"m","paths":[]}""", """{"message":"","paths":["ok.txt"]}""", """{"message":"m","paths":[5]}""", """{"message":"api_key=sk-abcdefghijklmnop123456","paths":["ok.txt"]}""" })
                True(!(await r.Run("git.commit", bad)).Ok, bad);
            True(r.Git("rev-parse", "HEAD") == head && r.Git("symbolic-ref", "--short", "HEAD") == "main" && r.Git("diff", "--cached", "--name-only") == "", "unchanged");
            True(r.Git("for-each-ref", "--format=%(refname)") == "refs/heads/main", "no new branch");
        });

        await c.T("nothing to commit leaves HEAD where it was and removes the new branch", async () =>
        {
            using var r = new GitTestRepo();
            var res = await r.Run("git.commit", """{"message":"m","paths":["a.txt"]}""");
            True(!res.Ok && res.Output == "nothing_to_commit", res.Output);
            True(r.Git("symbolic-ref", "--short", "HEAD") == "main" && r.Git("for-each-ref", "--format=%(refname)") == "refs/heads/main", "restored");
        });

        await c.T("a detached HEAD or a merge in progress is refused", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("a.txt", "two\n");
            File.WriteAllText(r.Full(".git/MERGE_HEAD"), r.Git("rev-parse", "HEAD") + "\n");
            True((await r.Run("git.commit", """{"message":"m","paths":["a.txt"]}""")).Output == "operation_in_progress", "merge");
            File.Delete(r.Full(".git/MERGE_HEAD"));
            r.Git("update-ref", "--no-deref", "HEAD", r.Git("rev-parse", "HEAD"));
            True((await r.Run("git.commit", """{"message":"m","paths":["a.txt"]}""")).Output == "detached_head", "detached");
        });

        await c.T("a git call that takes too long is stopped", async () =>
        {
            using var r = new GitTestRepo();
            var res = await r.Run("git.status", "{}", TimeSpan.FromMilliseconds(1));
            True(!res.Ok && res.Output == "timed_out", res.Output);
        });

        return c.Failed;
    }
}
