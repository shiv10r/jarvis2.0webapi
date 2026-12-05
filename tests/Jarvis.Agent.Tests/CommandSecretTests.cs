using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>Every path-like token and rev:path in a sandbox command goes through the secret path patterns.</summary>
static class CommandSecretTests
{
    static readonly string[] CommandTools = ["shell.run", "test.run", "build.run"];

    static PolicyRequest Cmd(string tool, string command) => Make(tool, Json(new { projectId = "prj_web", command }));

    static void Refused(string name, params string[] commands) => T(name, () =>
    {
        var wrong = (from c in commands
                     from tool in CommandTools
                     let d = Eval(Cmd(tool, c))
                     where d.Rule != "blocked.secret_file"
                     select $"{tool}: {c} -> {d.Rule}").ToList();
        True(wrong.Count == 0, $"{wrong.Count} not refused as secret: " + string.Join(" | ", wrong.Take(8)));
    });

    public static void Run()
    {
        Refused("command secrets: rev:path in every form",
            "git show HEAD:secrets.json", "git show main:config/credentials.yaml", "git show :0:appsettings.Production.json",
            "git show HEAD~1:.aws/credentials", "git show HEAD^:.ssh/config", "git show stash@{0}:certs/app.keystore",
            "git show HEAD:./service-account.json", "git show abc123:.envrc", "git show HEAD:server.key", "git show HEAD:.git/config",
            "git show origin/main:SECRETS.JSON", "git diff HEAD:a.txt HEAD:secrets/db.txt");
        Refused("command secrets: plain paths, option values and response files",
            "node x.js secrets.json", "python x.py secrets/db.txt", "python x.py .aws", "python x.py config\\.gnupg\\ring",
            "node x.js --file=secrets.json", "node x.js KEY=config/.kube/config", "node x.js --list=a.txt,secrets.json",
            "dotnet build @secrets.json", "node x.js -fsecrets.json", "git grep -fid_rsa x", "node x.js .azure/token", "node x.js secrets.json.",
            "pytest secrets.yml::test_a");
        Refused("command secrets: quotes, carets and escapes do not hide a name",
            "node x.js \"secrets.json\"", "node x.js sec\"\"rets.json", "node x.js sec''rets.json", "node x.js se^crets.json",
            "node x.js sec\\rets.json", "node x.js .e\\nv", "node x.js \"my dir/.ssh/x\"", "git show HEAD:\"secrets.json\"");
        Refused("command secrets: git pathspec magic",
            "git grep KEY -- :(glob)**/secrets.json", "git grep KEY -- :(icase)Secrets.JSON", "git grep KEY -- :!secrets.json",
            "git grep KEY -- :/secrets.json", "git diff -- :^id_rsa", "git grep KEY -- \":(top,literal).npmrc\"");
        Refused("command secrets: wildcards and braces that could expand to a secret",
            "git diff -- *.json", "git grep KEY -- secrets.js*", "git grep KEY -- server.k?y", "git grep KEY -- .e*", "git grep KEY -- .[e]nv",
            "git grep KEY -- {secrets.json,a}", "git grep KEY -- .{env,x}", "git grep KEY -- se{cr,}ets.json", "git grep KEY -- .ss*/config",
            "git grep KEY -- id_*", "git grep KEY -- *.pe*", "git grep KEY -- **/.*", "python x.py *.*", "git show HEAD:*.pem",
            "git grep KEY -- .gi?/config", "node x.js -f*.key");
        T("command secrets: a test filter is part of the command line", () =>
        {
            foreach (var filter in new[] { "secrets.json", ".env", "HEAD:id_rsa", "*.pem" })
                Expect(Make("test.run", Json(new { projectId = "prj_web", command = "git grep KEY", filter })), "blocked.secret_file", filter);
            Expect(Make("test.run", Json(new { projectId = "prj_web", filter = "secrets.json" })), "blocked.secret_file", "default command");
            foreach (var filter in new[] { "Name=x", "FullyQualifiedName~Login", "login page", "tests/test_a.py::test_login" })
                Expect(Make("test.run", Json(new { projectId = "prj_web", filter })), "allow", filter);
        });
        T("command secrets: git can read paths from stdin, so that is checked too", () =>
        {
            PolicyRequest In(string command, string stdin) => Make("shell.run", Json(new { projectId = "prj_web", command, stdin }));
            Expect(In("git log -p --stdin", "HEAD\n--\n.env\n"), "blocked.secret_file", "pathspec");
            Expect(In("git.exe show --stdin", "HEAD:secrets.json\r\n"), "blocked.secret_file", "rev:path");
            Expect(In("git log --stdin", "HEAD\nmain\n"), "allow", "revisions only");
            Expect(In("node scripts/check.mjs", "see secrets.json and .env"), "allow", "data for a script is not a path list");
        });
        T("command secrets: ordinary commands are not caught", () =>
        {
            foreach (var c in new[] { "git diff HEAD~1", "git log main..HEAD --format=%h", "git show HEAD:src/a.ts", "git show HEAD:.env.example",
                "git diff -- src/*.ts", "git diff -- *.cs", "git diff HEAD^ -- src", "git show stash@{0}", "git rev-parse @{u}", "git log -n5 --oneline",
                "git log --since=2.weeks --author=dev@example.com", "git log --grep=\"fix login\"", "node --test test/*.test.mjs", "node scripts/check.mjs",
                "dotnet test --filter Name=x", "dotnet test --filter FullyQualifiedName~Login", "dotnet run --project tests/x -c Release",
                "npm run build -- --mode=production", "npm run test:unit", "pytest -q tests/test_a.py::test_login", "python -m pytest -k \"a and not b\"" })
                Expect(Cmd("shell.run", c), "allow", c);
        });
        // Known cost of failing closed: "process.env" is also a legal file name. Agents search code with search.code.
        T("command secrets: a search term that looks like an env file is refused, search.code is not", () =>
        {
            Expect(Cmd("shell.run", "git grep process.env"), "blocked.secret_file", "git grep");
            Expect(Make("search.code", """{"projectId":"prj_web","query":"process.env"}"""), "allow", "search.code");
        });
        T("command secrets: long hostile input is still answered", () =>
        {
            foreach (var c in new[] { "node x.js -" + new string('a', 480), "node x.js " + string.Concat(Enumerable.Repeat("*a", 200)) + "b", "node x.js " + new string(':', 480) })
                True(Eval(Cmd("shell.run", c)) != null, "no decision");
        });
    }
}
