using System.Diagnostics;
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
        s.Add(SuiteExtensions.Unit, "cap boundary secret is dropped", CapBoundary);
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
