using System.Diagnostics;
using Jarvis.Runner.Runner;
using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tests;

public static class HardeningTests
{
    public static void Register(Suite s)
    {
        s.Fx(SuiteExtensions.Unit, "descendants killed after parent exits", KillTree);
        s.FxAsync(SuiteExtensions.Unit, "long line secret is masked", LongLineSecret);
        s.FxAsync(SuiteExtensions.Unit, "multi-line private key is masked", PrivateKey);
        s.Fx(SuiteExtensions.Unit, "hard link to outside file is blocked", HardLink);
        s.Fx(SuiteExtensions.Unit, "verified handle delete removes folder (rt-delete-handle)", NormalDelete);
        s.Fx(SuiteExtensions.Unit, "hard-linked child delete is refused (rt-delete-handle)", HardLinkedChildDelete);
        s.Fx(SuiteExtensions.Unit, "hard link swapped in after the check is refused (rt-delete-handle)", SwappedLinkDelete);
        s.Fx(SuiteExtensions.Unit, "hard-linked target write is refused before truncate (rt-write-create)", HardLinkedWrite);
        s.Fx(SuiteExtensions.Unit, "new file is created through a verified handle (rt-write-create)", VerifiedCreate);
        s.Add(SuiteExtensions.Unit, "cap boundary secret is dropped", CapBoundary);
        s.Fx(SuiteExtensions.Unit, "git show rev:path secret file is blocked", GitShowRevPathSecretBlocked, git: true);
        s.Fx(SuiteExtensions.Unit, "Windows job objects cap resources and deny over-limit usage (rt-job-limits)", JobLimitsCaps);
    }

    private static void KillTree(Fixture fx)
    {
        var marker = fx.W("child-marker.txt");
        var psi = new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/c start \"\" /b cmd /c \"ping -n 5 127.0.0.1 >nul & echo pwned > {marker}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var parent = Process.Start(psi)!;
        using var tree = ProcessTree.Create(parent);
        Thread.Sleep(300);
        tree.Kill();
        parent.WaitForExit(2000);
        Thread.Sleep(4000);
        Assert.True(!File.Exists(marker), "descendant survived the parent kill");
    }

    private static async Task LongLineSecret(Fixture fx)
    {
        var outcome = await Run(fx,
            $"for /l %i in (1,1,9000) do @<nul set /p \"=a\" & echo {Fixture.SecretValue}");
        Assert.True(!outcome.Stdout.Contains(Fixture.SecretValue, StringComparison.Ordinal), "secret leaked");
        Assert.True(outcome.Stdout.Contains(SecretMasker.Mask, StringComparison.Ordinal), "secret was not masked");
        Assert.True(outcome.SecretsMasked >= 1, "mask count was zero");
    }

    private static async Task PrivateKey(Fixture fx)
    {
        var outcome = await Run(fx,
            "echo -----BEGIN RSA PRIVATE KEY-----&echo sk-testvalue-1234567890abcdef&echo -----END RSA PRIVATE KEY-----");
        Assert.True(!outcome.Stdout.Contains("-----BEGIN", StringComparison.Ordinal), "private key header leaked");
        Assert.True(outcome.Stdout.Contains(SecretMasker.Mask, StringComparison.Ordinal), "private key was not masked");
        Assert.True(outcome.SecretsMasked >= 1, "mask count was zero");
    }

    private static void HardLink(Fixture fx)
    {
        if (!TryHardLink(fx.W("hard.txt"), fx.OutsideFile)) return;
        Assert.Blocked(fx.Call("fs.read", new { path = "hard.txt" }));
        Assert.Blocked(fx.Call("fs.write", new { path = "hard.txt", content = "x", overwrite = true }));
        Assert.True(File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside file was changed");
    }

    private static void NormalDelete(Fixture fx)
    {
        Directory.CreateDirectory(fx.W("ok"));
        File.WriteAllText(fx.W("ok/a.txt"), "x");
        var dry = fx.Call("fs.delete", new { paths = new[] { "ok" }, dryRun = true });
        Assert.True(dry.Ok, "dry run failed");
        var del = fx.Call("fs.delete", new { paths = new[] { "ok" }, dryRun = false, confirmCount = 1 });
        Assert.True(del.Ok, $"delete failed: {del.Error?.Code} {del.Error?.Message}");
        Assert.True(!Directory.Exists(fx.W("ok")), "folder was not deleted");
    }

    private static void HardLinkedChildDelete(Fixture fx)
    {
        Directory.CreateDirectory(fx.W("holder"));
        if (!TryHardLink(fx.W("holder/hard.txt"), fx.OutsideFile)) return;
        var dry = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = true });
        Assert.True(dry.Ok, "hard-link dry run failed");
        Assert.Equal(1, Convert.ToInt32(dry.Data!["count"]), "hard-link dry-run count");
        var del = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = false, confirmCount = 1 });
        Assert.Blocked(del);
        Assert.True(File.Exists(fx.W("holder/hard.txt")), "hard link was deleted by path");
        Assert.True(File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside file was changed");
    }

    private static void SwappedLinkDelete(Fixture fx)
    {
        Directory.CreateDirectory(fx.W("holder"));
        var dry = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = true });
        Assert.True(dry.Ok, "dry run failed");
        Assert.Equal(0, Convert.ToInt32(dry.Data!["count"]), "dry-run count");
        Assert.True(TryHardLink(fx.W("holder/swapped.txt"), fx.OutsideFile), "could not create the hard link");
        var del = fx.Call("fs.delete", new { paths = new[] { "holder" }, dryRun = false, confirmCount = 1 });
        Assert.Blocked(del);
        Assert.True(File.Exists(fx.W("holder/swapped.txt")), "target swapped in after the check was deleted by path");
        Assert.True(File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside file was changed");
    }

    private static void HardLinkedWrite(Fixture fx)
    {
        if (!TryHardLink(fx.W("linked.txt"), fx.OutsideFile)) return;
        var write = fx.Call("fs.write", new { path = "linked.txt", content = "overwrite", overwrite = true });
        Assert.Blocked(write);
        Assert.True(File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside file was changed through a hard link");
    }

    private static void VerifiedCreate(Fixture fx)
    {
        var write = fx.Call("fs.write", new { path = "new.txt", content = "created" });
        Assert.True(write.Ok, $"verified create failed: {write.Error?.Code} {write.Error?.Message}");
        Assert.Equal("created", File.ReadAllText(fx.W("new.txt")), "verified create content");
        Assert.Equal(true, Convert.ToBoolean(write.Data!["created"]), "created flag");
    }

    private static void GitShowRevPathSecretBlocked(Fixture fx)
    {
        var secret = "TOPSECRET_GIT_SHOW_VALUE";
        fx.Git("config", "user.name", "t");
        fx.Git("config", "user.email", "t@t");
        File.WriteAllText(fx.W(".env"), secret + "\n");
        fx.Git("add", "-f", ".env");
        fx.Git("commit", "-m", "add env");
        var show = fx.Call("shell.run", new { command = "git show HEAD:.env" });
        Assert.True(!show.Ok, "git show HEAD:.env should be denied");
        Assert.Equal("blocked.secret_file", show.Error?.Code, "git show rev:path error");
        Assert.True(!System.Text.Json.JsonSerializer.Serialize(show).Contains(secret, StringComparison.Ordinal), "secret leaked in show denial");

        var diff = fx.Call("git.diff", new { path = ".env" });
        var diffJson = System.Text.Json.JsonSerializer.Serialize(diff);
        Assert.True(!diffJson.Contains(secret, StringComparison.Ordinal), "secret leaked via git.diff");

        var log = fx.Call("shell.run", new { command = "git log -p -- .env" });
        var logJson = System.Text.Json.JsonSerializer.Serialize(log);
        Assert.True(!logJson.Contains(secret, StringComparison.Ordinal), "secret leaked via git log -p");
    }

    private static void JobLimitsCaps(Fixture fx)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"))
        {
            Arguments = "-n 30 127.0.0.1",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi)!;
        using var tree = ProcessTree.Create(proc);
        var applied = tree.VerifyLimits();
        Assert.True(applied.Ok, $"Windows job caps were not applied: {applied.Reason}");

        var caps = JobLimits.Default;
        var overMemory = caps.Check(new JobUsage(caps.MaxWorkingSetBytes + 1, 1, 1));
        Assert.Equal("deny", overMemory.Outcome, "rt-job-limits outcome");
        Assert.Equal("resource.limit", overMemory.Rule, "rt-job-limits rule");
        Assert.True(caps.Check(new JobUsage(1, caps.CpuRatePercent + 1, 1)).IsDeny, "CPU over-cap was allowed");
        Assert.True(caps.Check(new JobUsage(1, 1, caps.MaxProcesses + 1)).IsDeny, "process over-cap was allowed");
        Assert.True(caps.Check(new JobUsage(1, 1, 1)).Ok, "within-cap usage was denied");
        tree.Kill();
        proc.WaitForExit(2000);
    }

    private static async Task CapBoundary()
    {
        using var fx = new Fixture(maxOutput: 100);
        var outcome = await Run(fx,
            $"for /l %i in (1,1,120) do @<nul set /p \"=a\" & <nul set /p \"={Fixture.SecretValue}\"");
        Assert.True(!outcome.Stdout.Contains(Fixture.SecretValue, StringComparison.Ordinal), "secret leaked at the cap boundary");
        Assert.True(outcome.Truncated, "output was not marked truncated");
    }

    private static bool TryHardLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var psi = new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/c mklink /H \"{link}\" \"{target}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 && File.Exists(link);
    }

    private static Task<ProcessOutcome> Run(Fixture fx, string script)
    {
        var runner = new ProcessRunner(fx.Options, new SecretMasker([Fixture.SecretValue]));
        var request = new ProcessRequest(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", script], fx.Workspace,
            new Dictionary<string, string>(), TimeSpan.FromSeconds(10));
        return runner.RunAsync(request, CancellationToken.None);
    }
}
