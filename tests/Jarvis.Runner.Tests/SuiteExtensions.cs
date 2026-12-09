namespace Jarvis.Runner.Tests;

public static class SuiteExtensions
{
    public const string Escape = "escape";
    public const string Unit = "functional";

    /// <summary>Register a test that gets its own fixture, disposed afterwards.</summary>
    public static void Fx(this Suite s, string category, string name, Action<Fixture> body, bool git = false) =>
        s.Add(category, name, () => { using var fx = new Fixture(git); body(fx); });

    public static void FxAsync(this Suite s, string category, string name, Func<Fixture, Task> body, bool git = false) =>
        s.Add(category, name, async () => { using var fx = new Fixture(git); await body(fx); });

    /// <summary>Escape test: the call must be blocked and the canary must stay untouched.</summary>
    public static void Block(this Suite s, string name, string tool, Func<Fixture, object> args) =>
        s.Fx(Escape, name, fx =>
        {
            var r = fx.Call(tool, args(fx));
            Assert.Blocked(r);
            Assert.True(File.ReadAllText(fx.OutsideFile) == Fixture.Canary, "outside file was changed");
            Assert.True(!JsonLeaks(r), "result leaked the canary");
        });

    private static bool JsonLeaks(Jarvis.Runner.Tools.ToolResult r) =>
        System.Text.Json.JsonSerializer.Serialize(r).Contains(Fixture.Canary, StringComparison.Ordinal);

    public static (string Exe, string[] Args) Sh(string script) =>
        OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", script])
            : ("/bin/sh", ["-c", script]);
}
