namespace Jarvis.Runner.Sandbox;

/// <summary>
/// Builds the environment for a child process from scratch. The parent environment is never
/// copied; only a short name allow-list is read, everything else is set by the runner.
/// </summary>
public static class EnvScrubber
{
    private static readonly string[] PassThrough =
    [
        "PATH", "PATHEXT", "SystemRoot", "windir", "SystemDrive", "ComSpec", "OS",
        "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS", "LANG", "LC_ALL", "TERM", "DOTNET_ROOT",
    ];

    public const string DeadProxy = "http://127.0.0.1:9";

    public static Dictionary<string, string> Build(SandboxOptions o, bool network)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in PassThrough)
        {
            if (o.ParentEnvironment.TryGetValue(name, out var v)) env[name] = v;
        }

        var home = Path.Combine(o.ScratchRoot, "home");
        var tmp = Path.Combine(o.ScratchRoot, "tmp");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(tmp);
        foreach (var k in new[] { "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "DOTNET_CLI_HOME", "XDG_CONFIG_HOME" })
            env[k] = home;
        foreach (var k in new[] { "TEMP", "TMP", "TMPDIR" }) env[k] = tmp;

        // Read-only package cache so offline builds work; the cache holds no credentials.
        var nuget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        if (Directory.Exists(nuget)) env["NUGET_PACKAGES"] = nuget;

        env["CI"] = "1";
        env["NO_COLOR"] = "1";
        env["DOTNET_NOLOGO"] = "1";
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        env["npm_config_update_notifier"] = "false";
        env["npm_config_fund"] = "false";

        env["GIT_CONFIG_NOSYSTEM"] = "1";
        env["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        env["GIT_TERMINAL_PROMPT"] = "0";
        env["GIT_OPTIONAL_LOCKS"] = "0";
        env["GIT_AUTHOR_NAME"] = env["GIT_COMMITTER_NAME"] = "Jarvis";
        env["GIT_AUTHOR_EMAIL"] = env["GIT_COMMITTER_EMAIL"] = "jarvis@localhost";

        if (!network)
        {
            // Best effort without a firewall: well-behaved tools route through a dead proxy.
            foreach (var k in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" })
                env[k] = DeadProxy;
            env["NO_PROXY"] = "";
        }
        return env;
    }
}
