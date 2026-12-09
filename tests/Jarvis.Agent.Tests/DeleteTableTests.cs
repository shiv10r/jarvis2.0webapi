using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Every row of the delete table, for layered, strict and simple.</summary>
static class DeleteTableTests
{
    static string Del(string paths, string extra = "") => $$"""{"projectId":"prj_web","paths":[{{paths}}]{{extra}}}""";
    static string Live(string paths, int count) => Del(paths, $",\"dryRun\":false,\"confirmCount\":{count}");

    static PolicyEngine With(string policy) => new(PolicyConfig.Parse(Mutated(n => n["deletePolicy"] = policy)));

    static string Ten => string.Join(",", Enumerable.Range(0, 10).Select(i => $"\"src/f{i}.ts\""));

    public static void Run()
    {
        // row name, args, then the expected result for ask / code / build / owner.
        var rows = new (string Row, string Args, string Layered, string Strict, string Simple)[]
        {
            ("one file", Live("\"src/a.ts\"", 1), "tap", "delete.single.deny", "tap"),
            ("ten files", Live(Ten, 10), "tap_count", "delete.bulk.deny", "tap"),
            ("a folder", Live("\"dist\"", 42), "tap_count", "delete.bulk.deny", "tap"),
            ("a folder with a dot in its name", Live("\"dist.old\"", 3), "tap_count", "delete.bulk.deny", "tap"),
            ("a folder written with a slash", Live("\"out.d/\"", 1), "tap_count", "delete.bulk.deny", "tap"),
        };
        foreach (var (policy, engine) in new[] { ("layered", Engine), ("strict", With("strict")), ("simple", With("simple")) })
            T($"delete table ({policy}): sandbox rows; ask mode always denies", () =>
            {
                foreach (var row in rows)
                {
                    var want = policy switch { "layered" => row.Layered, "strict" => row.Strict, _ => row.Simple };
                    Expect(Make("fs.delete", row.Args, "ask"), "cap.mode", row.Row + " in ask", engine);
                    foreach (var mode in new[] { "code", "build", "owner" }) Expect(Make("fs.delete", row.Args, mode), want, $"{row.Row} in {mode}", engine);
                }
            });
        foreach (var policy in new[] { "layered", "strict", "simple" })
            T($"delete table ({policy}): the whole workspace is never an fs.delete", () =>
            {
                var engine = With(policy);
                foreach (var spelling in new[] { "\".\"", "\"./\"", "\".\\\\\"", "\"./.\"", "\"src/a.ts\",\".\"" })
                    foreach (var mode in new[] { "code", "build", "owner" })
                        Expect(Make("fs.delete", Live(spelling, 100), mode), "blocked.delete_workspace", $"{spelling} in {mode}", engine);
            });
        T("delete table: files outside the sandbox are refused in every mode", () =>
        {
            foreach (var p in new[] { "\"../other/a.ts\"", "\"C:/Users/me/a.txt\"", "\"/etc/hosts\"", "\"~/notes.txt\"" })
                foreach (var mode in new[] { "code", "build", "owner" }) Expect(Make("fs.delete", Live(p, 1), mode), "jail.path", p + " " + mode);
            foreach (var cmd in new[] { "del D:/notes/todo.txt", "rm -rf D:/code", "rmdir /s /q D:/code", "Remove-Item -Recurse D:/code" })
                Expect(Make("host.exec", $$"""{"command":"{{cmd}}","cwd":"D:/code"}""", "owner"), "blocked.host_delete", cmd);
        });
        T("delete table: history rewrite and branch deletion are blocked in every mode", () =>
        {
            foreach (var cmd in new[] { "git push --force", "git push origin --delete jarvis/x", "git branch -D jarvis/x", "git reset --hard HEAD~3",
                "git rebase -i HEAD~3", "git commit --amend", "git filter-branch --all", "git reflog expire --all", "git tag -d v1" })
                foreach (var mode in new[] { "ask", "code", "build", "owner" })
                    Expect(Make("shell.run", $$"""{"projectId":"prj_web","command":"{{cmd}}"}""", mode), "blocked.git_history", cmd + " " + mode);
            Expect(Make("fs.delete", Live("\".git\"", 10), "owner"), "blocked.git_history", ".git folder");
        });
        T("delete table: cloud resources, deploys and databases are blocked in every mode", () =>
        {
            foreach (var cmd in new[] { "az group delete -n x", "aws s3 rm s3://b --recursive", "gcloud projects delete p", "kubectl delete ns prod",
                "terraform destroy", "supabase db reset", "vercel remove x", "docker rm -f db", "gh repo delete owner/repo", "dotnet ef database drop",
                "psql -c \"drop database prod\"", "npm publish", "dotnet nuget push x.nupkg", "npm run deploy", "node scripts/deploy.js" })
                foreach (var mode in new[] { "code", "owner" })
                    Expect(Make("shell.run", Json(new { projectId = "prj_web", command = cmd }), mode), "blocked.cloud", cmd);
        });
        T("delete: the dry run is a read, even in ask mode, and needs no approval", () =>
        {
            foreach (var args in new[] { Del("\"dist\""), Del("\"dist\"", ",\"dryRun\":true") })
                foreach (var mode in new[] { "ask", "code" })
                {
                    var d = Eval("fs.delete", args, mode);
                    True(d.Outcome == PolicyDecision.Allow && d.Rule == "tier.T0.allow" && !d.SnapshotBefore, mode + " " + d.Rule);
                }
            Expect(Make("fs.delete", Del("\".git\"")), "blocked.git_history", "dry run of .git");
        });
        T("delete: a live delete needs the dry-run count", () =>
        {
            Expect(Make("fs.delete", Del("\"src/a.ts\"", ",\"dryRun\":false")), "schema.invalid", "no count");
            Expect(Make("fs.delete", Del("\"src/a.ts\",\"src/b.ts\"", ",\"dryRun\":false,\"confirmCount\":1")), "schema.invalid", "count below the list");
            Expect(Make("fs.delete", Del("\"src/a.ts\"", ",\"dryRun\":false,\"confirmCount\":0")), "schema.invalid", "zero");
        });
        T("delete: voice alone never approves one, under any delete policy", () =>
        {
            var voice = new Proof("voice", "dev_1", "phone", true, 0.99, true);
            foreach (var policy in new[] { "layered", "simple" })
                foreach (var row in rows)
                {
                    var d = With(policy).Evaluate(Make("fs.delete", row.Args));
                    True(ApprovalRules.Remaining(Config.Value, d.Approval!.Kind, [voice], 42).Count > 0, row.Row + " " + policy);
                }
        });
    }
}
