using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Tools;

public enum PathUse { Read, Write, Delete, Meta }

/// <summary>Shared services for the tool classes. Instance state only.</summary>
public sealed class ToolContext
{
    public ToolContext(SandboxOptions options, SecretMasker? masker = null)
    {
        Options = options;
        Jail = new PathJail(options.Root);
        Masker = masker ?? SecretMasker.FromEnvironment(options.ParentEnvironment);
        Runner = new ProcessRunner(options, Masker);
        Policy = new CommandPolicy(options, Jail);
    }

    public SandboxOptions Options { get; }
    public PathJail Jail { get; }
    public SecretMasker Masker { get; }
    public ProcessRunner Runner { get; }
    public CommandPolicy Policy { get; }

    /// <summary>Jail check plus per-use class rules (.git, secret files, self-modify).</summary>
    public (JailResult? Path, ToolResult? Failure) Guard(string? path, PathUse use)
    {
        var r = Jail.Resolve(path);
        if (!r.Ok) return (null, ToolResult.Fail("jail.path", r.Message ?? "Path leaves the workspace."));
        var cls = PathRules.Classify(r.Relative);
        ToolResult? fail = (cls, use) switch
        {
            (PathClass.Git, PathUse.Delete) => ToolResult.Fail("blocked.git_history", "The .git folder cannot be deleted."),
            (PathClass.Git, PathUse.Write) => ToolResult.Fail("blocked.self_modify", "The .git folder (hooks, config) cannot be written."),
            (PathClass.Git, PathUse.Read or PathUse.Meta) => ToolResult.Fail("jail.path", "The .git folder is not readable."),
            (PathClass.Secret, PathUse.Read or PathUse.Meta) => ToolResult.Fail("blocked.secret_file", "Secret and key files are not readable."),
            (PathClass.Secret, PathUse.Write or PathUse.Delete) => ToolResult.Fail("blocked.secret_file", "Secret and key files are not writable."),
            (PathClass.SelfModify, PathUse.Write or PathUse.Delete) =>
                ToolResult.Fail("blocked.self_modify", "Policy, CI and guard files cannot be changed by the agent."),
            _ => null,
        };
        return fail is null ? (r, null) : (null, fail);
    }

    public string HooklessGitConfigDir()
    {
        var d = Path.Combine(Options.ScratchRoot, "nohooks");
        Directory.CreateDirectory(d);
        return d;
    }
}
