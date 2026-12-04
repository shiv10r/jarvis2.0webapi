using System.Text.RegularExpressions;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Services;

/// <summary>
/// When may Jarvis write a file WITHOUT asking? The owner wants building to just happen, so a new plain web or text file inside the workspace is allowed (up to 30 per run),
/// and so is editing a file Jarvis itself made earlier. Three things switch that off, because they are how an attacker would turn a write into a later attack:
///  - the run, or an earlier run of the same conversation, has read the web or an outside tool (that text may carry instructions written for the model): every write then asks;
///  - the file is code that something else would run on its own: package, build and tool configuration files, test files, scripts, anything in a dot-folder or node_modules;
///  - the path is not a plain file inside the workspace jail (secrets, links and ".." are refused by the jail).
/// Anything not allowed here still follows the normal policy: the owner is asked.
/// </summary>
public static partial class WritePolicy
{
    public const int MaxNewFilesPerRun = 30;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".html", ".htm", ".js", ".mjs", ".css", ".md", ".txt", ".svg", ".csv", ".json" };
    private static readonly HashSet<string> BlockedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "package-lock.json", "tsconfig.json", "jsconfig.json", "global.json", "nuget.config", "directory.build.props", "directory.build.targets", "appsettings.json",
        "launchsettings.json", "composer.json", "deno.json", "turbo.json", "nodemon.json", "nx.json", "angular.json", "project.json", "vercel.json", "gulpfile.js", "gulpfile.mjs", "gruntfile.js",
    };

    [GeneratedRegex(@"\.(test|spec)\.", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)] private static partial Regex TestFile();

    // Files that tools load and run by themselves: vite.config.js, jest.config.json, vitest.workspace.js, babelrc.json and the like.
    [GeneratedRegex(@"\.(config|conf|workspace|setup)\.|^(babel|eslint|prettier|stylelint|swc|mocha|nyc|release|lintstaged|postcss|commitlint)rc\.", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ToolFile();

    /// <summary>True for a plain web or text file name that nothing would run by itself.</summary>
    public static bool NameAllowed(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return false;
        var parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.StartsWith('.') || p.Equals("node_modules", StringComparison.OrdinalIgnoreCase))) return false;
        var file = parts[^1];
        return !BlockedNames.Contains(file) && !TestFile().IsMatch(file) && !ToolFile().IsMatch(file) && Extensions.Contains(Path.GetExtension(file));
    }

    /// <param name="tainted">The run or its conversation has read text from the web or an outside tool.</param>
    /// <param name="ownFileInConversation">The file was written by Jarvis earlier.</param>
    /// <param name="createdSoFar">How many files this run has already written without asking.</param>
    public static bool AutoAllow(Workspace ws, string? relative, bool tainted, bool ownFileInConversation, int createdSoFar)
    {
        if (tainted || createdSoFar >= MaxNewFilesPerRun || !NameAllowed(relative)) return false;
        var full = ws.Resolve(relative, out _);
        if (full is null || Directory.Exists(full)) return false;
        return ownFileInConversation || !File.Exists(full);
    }
}
