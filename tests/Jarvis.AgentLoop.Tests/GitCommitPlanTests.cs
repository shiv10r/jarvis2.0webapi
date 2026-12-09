using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using static Jarvis.AgentLoop.Tests.Checks;

namespace Jarvis.AgentLoop.Tests;

/// <summary>What the git.commit approval card shows, and that nothing is committed once the files or the branch differ from what was shown.</summary>
internal static class GitCommitPlanTests
{
    private const string Args = """{"message":"Fix it","paths":["a.txt","new.txt","gone.txt"]}""";

    /// <summary>A repository with one modified, one new and one deleted file, all listed by <see cref="Args"/>.</summary>
    private static GitTestRepo Changed()
    {
        var r = new GitTestRepo();
        r.Write("gone.txt", "bye\n");
        r.Git("add", "gone.txt");
        r.Git("commit", "-q", "-m", "gone");
        r.Write("a.txt", "one\ntwo\n");
        r.Write("new.txt", "n1\nn2\n");
        File.Delete(r.Full("gone.txt"));
        return r;
    }

    private static async Task<GitCommitPreview> Approve(GitTestRepo r, PlanGuard guard, string args)
    {
        var plan = await GitCommitPlan.BuildAsync(r.Ws, args, default);
        guard.Record(args, plan.Hash);
        return plan;
    }

    private static Task<ToolResult> Commit(GitTestRepo r, PlanGuard guard, string args) =>
        LocalGitTools.Create(r.Ws, guard: guard).Single(t => t.Spec.Name == "git.commit").RunAsync(JsonDocument.Parse(args).RootElement.Clone(), default);

    private static string State(GitTestRepo r) =>
        string.Join('|', r.Git("symbolic-ref", "HEAD"), r.Git("for-each-ref", "--format=%(refname) %(objectname)"), r.Git("diff", "--cached", "--name-status"));

    public static async Task<int> Run()
    {
        if (!GitTestRepo.HasGit()) { Console.WriteLine("SKIP git commit plan: git is not on PATH"); return 0; }
        var c = new Checks("git commit plan");

        await c.T("the plan shows the target branch, every file with line counts and the diff, and changes nothing", async () =>
        {
            using var r = Changed();
            var before = State(r);
            var plan = await GitCommitPlan.BuildAsync(r.Ws, Args, default);
            var t = plan.Text;
            Need(t.Contains("Branch: jarvis/fix-it (new, from main)"), t);
            Need(t.Contains("a.txt  +1 -0") && t.Contains("new.txt  +2 -0 (new)") && t.Contains("gone.txt  +0 -1 (deleted)"), t);
            Need(t.Contains("+two") && t.Contains("+n2") && t.Contains("-bye"), t);
            Need(plan.Hash.Length > 0 && State(r) == before, "nothing changed");
        });

        await c.T("approved and unchanged: the commit goes to the branch that was shown", async () =>
        {
            using var r = Changed();
            var guard = new PlanGuard();
            await Approve(r, guard, Args);
            var res = await Commit(r, guard, Args);
            Need(res.Ok && res.Output.Contains("\"jarvis/fix-it\""), res.Output);
        });

        await c.T("on a jarvis/ branch the plan names that branch", async () =>
        {
            using var r = Changed();
            r.Git("symbolic-ref", "HEAD", "refs/heads/jarvis/work");
            r.Git("update-ref", "refs/heads/jarvis/work", "main");
            var guard = new PlanGuard();
            var plan = await Approve(r, guard, Args);
            Need(plan.Text.Contains("Branch: jarvis/work") && !plan.Text.Contains("(new,"), plan.Text);
            Need((await Commit(r, guard, Args)).Ok, "commit");
        });

        var changes = new (string Name, Action<GitTestRepo> Change)[]
        {
            ("a modified file edited again", r => r.Write("a.txt", "one\nTWO\n")),
            ("a new file edited", r => r.Write("new.txt", "n1\nevil\n")),
            ("a new file removed", r => File.Delete(r.Full("new.txt"))),
            ("a deleted file back again", r => r.Write("gone.txt", "back\n")),
            ("a modified file deleted", r => File.Delete(r.Full("a.txt"))),
            ("another branch checked out at the same commit", r => { r.Git("update-ref", "refs/heads/other", "HEAD"); r.Git("symbolic-ref", "HEAD", "refs/heads/other"); }),
            ("the branch moved to another commit", r => r.Git("update-ref", "refs/heads/main", "HEAD~1")),
            ("the shown new branch name taken meanwhile", r => r.Git("update-ref", "refs/heads/jarvis/fix-it", "HEAD")),
        };
        foreach (var (name, change) in changes)
            await c.T("refused after approval: " + name, async () =>
            {
                using var r = Changed();
                var guard = new PlanGuard();
                await Approve(r, guard, Args);
                change(r);
                var before = State(r);
                var res = await Commit(r, guard, Args);
                Need(!res.Ok && res.Output.StartsWith("plan_changed"), res.Output);
                Need(State(r) == before, "a refusal changed the repository");
            });

        await c.T("without an approval, or a second time on one approval, nothing is committed", async () =>
        {
            using var r = Changed();
            var guard = new PlanGuard();
            Need((await Commit(r, guard, Args)).Output.StartsWith("plan_changed"), "never approved");
            await Approve(r, guard, Args);
            Need((await Commit(r, guard, Args)).Ok, "first");
            r.Write("a.txt", "three\n");
            r.Write("gone.txt", "x\n");
            Need((await Commit(r, guard, Args)).Output.StartsWith("plan_changed"), "second use");
        });

        await c.T("secrets are redacted in the preview, and refused files show no content", async () =>
        {
            using var r = new GitTestRepo();
            r.Write("old.txt", "-----BEGIN PRIVATE KEY-----\nMIIEvOLDKEYBODY\n-----END PRIVATE KEY-----\n");
            r.Git("add", "old.txt");
            r.Git("commit", "-q", "-m", "oops");
            File.Delete(r.Full("old.txt"));
            r.Write("a.txt", "one\npassword=hunter2hunter2\n");
            r.Write("conf.txt", "api_key: abcdef1234567890\n");
            r.Write("leak.txt", "visible-part\n-----BEGIN RSA PRIVATE KEY-----\nMIIEvNEWKEYBODY\n");
            r.Write(".env", "VALUE=do-not-show\n");
            var plan = await GitCommitPlan.BuildAsync(r.Ws, """{"message":"m","paths":["old.txt","a.txt","conf.txt","leak.txt",".env","../x"]}""", default);
            var t = plan.Text;
            foreach (var secret in new[] { "hunter2", "abcdef1234567890", "OLDKEYBODY", "NEWKEYBODY", "visible-part", "do-not-show" })
                Need(!t.Contains(secret), secret + " shown:\n" + t);
            Need(t.Contains(OutputRedactor.Mask), t);
            Need(t.Contains("leak.txt  (will be refused: blocked.secret_in_content)") && t.Contains(".env  (will be refused: path_secret)"), t);
        });

        await c.T("a folder that took the place of a file does not show the files under it", async () =>
        {
            using var r = new GitTestRepo();
            File.Delete(r.Full("a.txt"));
            r.Write("a.txt/.env", "VALUE=do-not-show\n");
            r.Git("add", "-A", "-f");
            var plan = await GitCommitPlan.BuildAsync(r.Ws, """{"message":"m","paths":["a.txt"]}""", default);
            Need(!plan.Text.Contains("do-not-show") && plan.Text.Contains("will be refused"), plan.Text);
        });

        await c.T("a long diff is clipped and says so; every file stays listed", async () =>
        {
            using var r = new GitTestRepo();
            var big = string.Concat(Enumerable.Range(0, 5_000).Select(i => $"line number {i}\n"));
            var names = Enumerable.Range(0, 60).Select(i => $"f{i}.txt").ToArray();
            foreach (var n in names) r.Write(n, big);
            r.Write("a.txt", big);
            var plan = await GitCommitPlan.BuildAsync(r.Ws, JsonSerializer.Serialize(new { message = "m", paths = names.Append("a.txt") }), default);
            Need(plan.Text.Length < 30_000, "length " + plan.Text.Length);
            Need(plan.Text.Contains("(clipped)") && names.All(n => plan.Text.Contains($"{n}  +5000 -0 (new)")), "listed");
            Need(plan.Text.Contains("a.txt  +5000 -1"), "tracked counts");
        });

        await c.T("a first commit in an empty repository can be shown and approved", async () =>
        {
            using var r = new GitTestRepo(commit: false);
            r.Write("x.txt", "hello\n");
            var args = """{"message":"start","paths":["x.txt"]}""";
            var guard = new PlanGuard();
            var plan = await Approve(r, guard, args);
            Need(plan.Text.Contains("Branch: jarvis/start") && plan.Text.Contains("x.txt  +1 -0 (new)") && plan.Text.Contains("+hello"), plan.Text);
            Need((await Commit(r, guard, args)).Ok, "commit");
        });

        await c.T("when the plan cannot be read it says so and the hash never matches", async () =>
        {
            using var r = new GitTestRepo();
            foreach (var args in new[] { """{"message":"m"}""", """{"message":"m","paths":["a.txt"],"repo":"missing"}""", "not json" })
            {
                var plan = await GitCommitPlan.BuildAsync(r.Ws, args, default);
                Need(plan.Hash == "" && plan.Text.Contains("will be refused"), args + ": " + plan.Text);
            }
        });

        return c.Failed;
    }
}
