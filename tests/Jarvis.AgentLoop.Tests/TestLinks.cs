using System.Diagnostics;

namespace Jarvis.AgentLoop.Tests;

/// <summary>A folder link that leaves the workspace: a junction on Windows (no admin right needed), a symbolic link elsewhere.</summary>
internal static class TestLinks
{
    public static void Folder(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return; }
        var psi = new ProcessStartInfo("cmd.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "/d", "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 || !Directory.Exists(link)) throw new Exception("could not create the folder link for this test");
    }
}
