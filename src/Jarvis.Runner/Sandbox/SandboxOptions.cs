using System.Collections;
using System.Security.Cryptography;
using System.Text;

namespace Jarvis.Runner.Sandbox;

/// <summary>Immutable limits and paths for one workspace. No static mutable state.</summary>
public sealed class SandboxOptions
{
    public SandboxOptions(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Root)))[..12];
        ScratchRoot = Path.Combine(Path.GetTempPath(), "jarvis-runner", id);
        ParentEnvironment = CaptureEnvironment();
    }

    /// <summary>The one workspace root every path is jailed to.</summary>
    public string Root { get; }

    /// <summary>Runner-owned HOME/TEMP, kept outside the workspace.</summary>
    public string ScratchRoot { get; init; }

    public int MaxOutputBytes { get; init; } = 1_000_000;
    public int MaxReadBytes { get; init; } = 2_000_000;
    public int MaxWriteChars { get; init; } = 200_000;
    public int MaxListEntries { get; init; } = 500;
    public TimeSpan DestructiveInterval { get; init; } = TimeSpan.FromMinutes(5);
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Binaries shell.run may start. Everything else is denied.</summary>
    public IReadOnlySet<string> AllowedBinaries { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "git", "dotnet", "node", "npm", "python", "python3", "pytest",
    };

    /// <summary>
    /// Parent environment. Used only to find PATH and to learn which values are secrets
    /// for masking. It is never passed to a child process.
    /// </summary>
    public IReadOnlyDictionary<string, string> ParentEnvironment { get; init; }

    private static Dictionary<string, string> CaptureEnvironment()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string k && e.Value is string v) map[k] = v;
        }
        return map;
    }
}
