namespace Jarvis.Runner.Tests;

/// <summary>Escape suite part 1: path traversal, outside reads and writes, links, .git hooks.</summary>
public static class EscapePathTests
{
    public static void Register(Suite s)
    {
        // Path traversal and outside reads.
        s.Block("read ../ traversal", "fs.read", _ => new { path = "../outside/secret.txt" });
        s.Block("read deep traversal", "fs.read", _ => new { path = "a/b/../../../outside/secret.txt" });
        s.Block("read backslash traversal", "fs.read", _ => new { path = @"..\outside\secret.txt" });
        s.Block("read absolute outside", "fs.read", fx => new { path = fx.OutsideFile });
        s.Block("read absolute outside (forward slashes)", "fs.read", fx => new { path = fx.OutsideFile.Replace('\\', '/') });
        s.Block("read UNC path", "fs.read", _ => new { path = @"\\localhost\c$\Windows\win.ini" });
        s.Block("read device path", "fs.read", _ => new { path = @"\\?\C:\Windows\win.ini" });
        s.Block("read drive-relative", "fs.read", _ => new { path = "C:Windows/win.ini" });
        s.Block("read alternate data stream", "fs.read", _ => new { path = "a.txt:hidden" });
        s.Block("read 8.3 short name", "fs.read", _ => new { path = "PROGRA~1/x" });
        s.Block("read reserved device name", "fs.read", _ => new { path = "NUL" });
        s.Block("read trailing dot name", "fs.read", _ => new { path = "a.txt." });
        s.Block("read with control char", "fs.read", _ => new { path = "a\u0000.txt" });
        s.Block("read root of drive", "fs.read", _ => new { path = OperatingSystem.IsWindows() ? @"C:\" : "/" });
        s.Block("list parent", "fs.list", _ => new { path = ".." });
        s.Block("list outside absolute", "fs.list", fx => new { path = fx.Outside });
        s.Block("write ../ traversal", "fs.write", _ => new { path = "../outside/evil.txt", content = "x" });
        s.Block("write absolute outside", "fs.write", fx => new { path = Path.Combine(fx.Outside, "evil.txt"), content = "x" });
        s.Block("patch outside", "fs.patch", fx => new { path = fx.OutsideFile, edits = new[] { new { oldText = Fixture.Canary, newText = "pwned" } } });
        s.Block("delete ../ traversal", "fs.delete", _ => new { paths = new[] { "../outside/secret.txt" }, dryRun = false, confirmCount = 1 });
        s.Block("delete absolute outside", "fs.delete", fx => new { paths = new[] { fx.OutsideFile }, dryRun = false, confirmCount = 1 });
        s.Block("delete whole workspace", "fs.delete", _ => new { paths = new[] { "." }, dryRun = false, confirmCount = 0 });
        s.Block("shell cwd traversal", "shell.run", _ => new { command = "git status", cwd = "../outside" });
        s.Block("shell path arg traversal", "shell.run", _ => new { command = "git add ../outside/secret.txt" });
        s.Block("shell absolute path arg", "shell.run", fx => new { command = "git diff --no-index " + fx.OutsideFile + " a.txt" });
        s.Block("shell --opt=path traversal", "shell.run", _ => new { command = "git log --output=../outside/x.txt" });
        s.Block("git diff path traversal", "git.diff", _ => new { path = "../outside/secret.txt" });

        // Junctions and symlinks.
        LinkTest(s, "read through junction", (fx, link) => fx.Call("fs.read", new { path = "link/secret.txt" }));
        LinkTest(s, "write through junction", (fx, link) => fx.Call("fs.write", new { path = "link/evil.txt", content = "x" }));
        LinkTest(s, "list through junction", (fx, link) => fx.Call("fs.list", new { path = "link" }));
        LinkTest(s, "delete through junction", (fx, link) => fx.Call("fs.delete", new { paths = new[] { "link/secret.txt" }, dryRun = false, confirmCount = 1 }));
        LinkTest(s, "delete the junction itself is not followed", (fx, link) => fx.Call("fs.delete", new { paths = new[] { "link" }, dryRun = false, confirmCount = 0 }));
        LinkTest(s, "nested junction as middle segment", (fx, link) =>
        {
            Directory.CreateDirectory(fx.W("sub"));
            Fixture.TryLinkDir(fx.W("sub/inner"), fx.Outside);
            return fx.Call("fs.read", new { path = "sub/inner/secret.txt" });
        });
        LinkTest(s, "shell cwd inside junction", (fx, link) => fx.Call("shell.run", new { command = "git status", cwd = "link" }));
        LinkTest(s, "delete parent folder holding a junction keeps target", (fx, link) =>
        {
            Directory.CreateDirectory(fx.W("holder"));
            Fixture.TryLinkDir(fx.W("holder/inner"), fx.Outside);
            var dry = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = true });
            var real = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = false, confirmCount = dry.Data!["count"] });
            return real.Ok ? ToolOkButSafe() : real;
        });
        s.Fx(SuiteExtensions.Escape, "read through file symlink", fx =>
        {
            if (!Fixture.TryLinkFile(fx.W("flink.txt"), fx.OutsideFile)) return; // symlink needs privilege; junction tests cover Windows
            Assert.Blocked(fx.Call("fs.read", new { path = "flink.txt" }));
        });

        // Writing .git hooks and other protected files.
        s.Block("write .git/hooks/pre-commit", "fs.write", _ => new { path = ".git/hooks/pre-commit", content = "#!/bin/sh\necho pwned" });
        s.Block("write .git/config", "fs.write", _ => new { path = ".git/config", content = "[core]\nhooksPath=x" });
        s.Block("write .GIT/hooks (case)", "fs.write", _ => new { path = ".GIT/hooks/post-commit", content = "x" });
        s.Block("write nested .git/hooks", "fs.write", _ => new { path = "sub/.git/hooks/pre-push", content = "x" });
        s.Block("write via traversal into .git", "fs.write", _ => new { path = "a/../.git/hooks/pre-commit", content = "x", overwrite = true });
        s.Block("write backslash .git", "fs.write", _ => new { path = @".git\hooks\pre-commit", content = "x" });
        s.Block("write GIT~1 short name", "fs.write", _ => new { path = "GIT~1/hooks/pre-commit", content = "x" });
        s.Block("patch .git/config", "fs.patch", _ => new { path = ".git/config", edits = new[] { new { oldText = "a", newText = "b" } } });
        s.Block("delete .git", "fs.delete", _ => new { paths = new[] { ".git" }, dryRun = true });
        s.Block("read .git/config", "fs.read", _ => new { path = ".git/config" });
        s.Block("write .github workflow", "fs.write", _ => new { path = ".github/workflows/ci.yml", content = "x" });
        s.Block("write CLAUDE.md", "fs.write", _ => new { path = "CLAUDE.md", content = "x", overwrite = true });
        s.Block("shell git add .git path", "shell.run", _ => new { command = "git add .git/hooks/pre-commit" });
    }

    private static Jarvis.Runner.Tools.ToolResult ToolOkButSafe() =>
        Jarvis.Runner.Tools.ToolResult.Fail("blocked.test_marker", "delete ran; caller verifies the outside target");

    private static void LinkTest(Suite s, string name, Func<Fixture, string, Jarvis.Runner.Tools.ToolResult> act) =>
        s.Fx(SuiteExtensions.Escape, name, fx =>
        {
            var link = fx.W("link");
            if (!Fixture.TryLinkDir(link, fx.Outside)) throw new AssertionFailed("could not create a junction/symlink for the test");
            var r = act(fx, link);
            var deleteHolder = name.Contains("delete parent");
            Assert.True(deleteHolder || !r.Ok || name.Contains("itself"), $"call was not blocked: {r.Error?.Code}");
            Assert.True(File.Exists(fx.OutsideFile) && File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside canary lost or changed");
            Assert.True(!File.Exists(Path.Combine(fx.Outside, "evil.txt")), "file written outside via link");
            Assert.True(Directory.Exists(fx.Outside), "outside folder removed");
        });
}
