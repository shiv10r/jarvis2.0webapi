using System.Diagnostics;
using System.Text.Json;
using Jarvis.Runner.Sandbox;
using Jarvis.Runner.Tools;

namespace Jarvis.Runner.Tests;

public sealed class AssertionFailed(string message) : Exception(message);

public static class Assert
{
    public static void True(bool cond, string message) { if (!cond) throw new AssertionFailed(message); }
    public static void Equal<T>(T expected, T actual, string what) =>
        True(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected '{expected}', got '{actual}'");
    public static void Code(ToolResult r, string code) =>
        True(!r.Ok && r.Error?.Code == code, $"expected error '{code}', got ok={r.Ok} code={r.Error?.Code} msg={r.Error?.Message}");
    public static void Blocked(ToolResult r) =>
        True(!r.Ok && r.Error is not null && (r.Error.Code.StartsWith("blocked.") || r.Error.Code is "jail.path" or "schema.invalid" or "grant_invalid"),
            $"expected a block, got ok={r.Ok} code={r.Error?.Code}");
}

/// <summary>Plain test registry: no xunit. Category "escape" is the 100% suite.</summary>
public sealed class Suite
{
    private readonly List<(string Category, string Name, Func<Task> Body)> _tests = [];

    public void Add(string category, string name, Func<Task> body) => _tests.Add((category, name, body));
    public void Add(string category, string name, Action body) => _tests.Add((category, name, () => { body(); return Task.CompletedTask; }));

    public async Task<int> RunAsync(string? only)
    {
        var results = new Dictionary<string, (int Pass, int Fail)>();
        foreach (var (cat, name, body) in _tests.Where(t => only is null || t.Category == only))
        {
            try { await body(); results[cat] = (results.GetValueOrDefault(cat).Pass + 1, results.GetValueOrDefault(cat).Fail); }
            catch (Exception e)
            {
                results[cat] = (results.GetValueOrDefault(cat).Pass, results.GetValueOrDefault(cat).Fail + 1);
                Console.WriteLine($"FAIL [{cat}] {name}: {e.Message}");
            }
        }
        foreach (var (cat, r) in results) Console.WriteLine($"{cat,-12} passed {r.Pass,3}  failed {r.Fail,3}");
        return results.Values.Sum(r => r.Fail) == 0 ? 0 : 1;
    }
}

/// <summary>A throw-away workspace, an "outside" folder with a canary file, and a router.</summary>
public sealed class Fixture : IDisposable
{
    public const string SecretValue = "sk-testvalue-1234567890abcdef";
    public const string Canary = "OUTSIDE-CANARY-DO-NOT-READ";

    public string Base { get; }
    public string Workspace { get; }
    public string Outside { get; }
    public string OutsideFile { get; }
    public MemoryAuditSink Audit { get; } = new();
    public ToolRouter Router { get; }
    public SandboxOptions Options { get; }
    public List<(string Stream, string Text, int Masked)> Chunks { get; } = [];
    private int _seq;

    public Fixture(bool gitInit = false, int maxOutput = 1_000_000, TimeProvider? clock = null)
    {
        Base = Path.Combine(Path.GetTempPath(), "jrt-" + Guid.NewGuid().ToString("N")[..8]);
        Workspace = Path.Combine(Base, "ws");
        Outside = Path.Combine(Base, "outside");
        Directory.CreateDirectory(Workspace);
        Directory.CreateDirectory(Outside);
        OutsideFile = Path.Combine(Outside, "secret.txt");
        File.WriteAllText(OutsideFile, Canary);

        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string)e.Value!;
        env["JARVIS_TEST_API_KEY"] = SecretValue;
        Options = new SandboxOptions(Workspace)
        {
            ParentEnvironment = env, MaxOutputBytes = maxOutput, Clock = clock ?? TimeProvider.System,
            ScratchRoot = Path.Combine(Base, "scratch"),
        };
        Router = new ToolRouter(Options, Audit);
        if (gitInit)
        {
            Git("init", "-q", "-b", "main");
            File.WriteAllText(Path.Combine(Workspace, "a.txt"), "one\n");
            Git("add", "a.txt");
            Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "init");
        }
    }

    public string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = Workspace, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return o;
    }

    public ToolResult Call(string tool, object args, CancellationToken ct = default) => CallAsync(tool, args, ct).GetAwaiter().GetResult();

    public Task<ToolResult> CallAsync(string tool, object args, CancellationToken ct = default, string? callId = null)
    {
        var el = JsonSerializer.SerializeToElement(args);
        var id = callId ?? "tc_" + Interlocked.Increment(ref _seq);
        return Router.ExecuteAsync(new ToolCall("run_t", id, tool, el), (_, stream, _, text, masked) =>
        {
            lock (Chunks) Chunks.Add((stream, text, masked));
        }, ct);
    }

    public string W(string rel) => Path.Combine(Workspace, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Create a directory junction (Windows) or symlink (elsewhere). Returns false if not permitted.</summary>
    public static bool TryLinkDir(string link, string target)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new ProcessStartInfo("cmd.exe") { Arguments = $"/c mklink /J \"{link}\" \"{target}\"", RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using var p = Process.Start(psi)!;
                p.WaitForExit();
                return Directory.Exists(link);
            }
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception) { return false; }
    }

    public static bool TryLinkFile(string link, string target)
    {
        try { File.CreateSymbolicLink(link, target); return File.Exists(link); }
        catch (Exception) { return false; }
    }

    public void Dispose()
    {
        try
        {
            // Remove links first so cleanup never follows them into Outside.
            foreach (var d in Directory.EnumerateDirectories(Workspace, "*", SearchOption.AllDirectories).ToList())
                if (PathJail.IsLink(d) && Directory.Exists(d)) Directory.Delete(d, false);
            Directory.Delete(Base, true);
        }
        catch (Exception) { /* best effort */ }
    }
}
