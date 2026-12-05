using System.Diagnostics;
using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>A throwaway workspace with a real git repository in it, plus the small helpers the git tool tests share.</summary>
internal sealed class GitTestRepo : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "jarvis-git-test-" + Guid.NewGuid().ToString("N")[..8]);
    public string Root { get; }
    public string Outside => temp;
    public Workspace Ws { get; }

    public GitTestRepo(string sub = "", bool commit = true)
    {
        var wsRoot = Path.Combine(temp, "ws");
        Root = sub.Length == 0 ? wsRoot : Path.Combine(wsRoot, sub);
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(temp, "empty"), "");
        Ws = new Workspace(wsRoot);
        Git("init", "-q");
        Git("symbolic-ref", "HEAD", "refs/heads/main");
        foreach (var (k, v) in new[] { ("user.name", "Tester"), ("user.email", "t@example.com"), ("core.autocrlf", "false") }) Git("config", k, v);
        if (!commit) return;
        Write("a.txt", "one\n");
        Git("add", "a.txt");
        Git("commit", "-q", "-m", "first");
    }

    public string Full(string name) => Path.Combine(Root, name);

    public void Write(string name, string text)
    {
        var full = Full(name);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    public string Read(string name) => File.ReadAllText(Full(name));

    /// <summary>Plain git for setting a test up (the system and global config of this computer are switched off).</summary>
    public string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(temp, "empty");
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception($"setup git {string.Join(' ', args)}: {err.Result}");
        return output.Trim();
    }

    public Task<ToolResult> Run(string tool, string json, TimeSpan? timeout = null) =>
        LocalGitTools.Create(Ws, timeout).Single(t => t.Spec.Name == tool).RunAsync(JsonDocument.Parse(json).RootElement.Clone(), default);

    public static bool HasGit()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("git", "--version") { RedirectStandardOutput = true })!;
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public void Dispose()
    {
        try
        {
            // A junction made by a test is removed first, so deleting the temp folder never walks through it.
            foreach (var d in Directory.EnumerateDirectories(temp, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Where(d => new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList())
                Directory.Delete(d);
            foreach (var f in Directory.EnumerateFiles(temp, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                File.SetAttributes(f, FileAttributes.Normal); // git marks its object files read only
            Directory.Delete(temp, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a leftover temp folder is harmless */ }
    }
}

/// <summary>Collects PASS / FAIL lines for one test class.</summary>
internal sealed class Checks(string prefix)
{
    public int Failed { get; private set; }

    public async Task T(string name, Func<Task> body)
    {
        try { await body(); Console.WriteLine($"PASS {prefix}: {name}"); }
        catch (Exception e) { Failed++; Console.WriteLine($"FAIL {prefix}: {name}: {e.Message}"); }
    }

    public static void Need(bool v, string what) { if (!v) throw new Exception(what); }
}
