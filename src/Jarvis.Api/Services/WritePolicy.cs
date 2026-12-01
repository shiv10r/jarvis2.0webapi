using System.Text.RegularExpressions;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Services;

/// <summary>
/// When may Jarvis write a file WITHOUT asking? The owner wants building to just happen, so a new plain web or text file inside the workspace is allowed (up to 30 per run),
/// and so is editing a file Jarvis itself made earlier in the same conversation. Three things switch that off, because they are how an attacker would turn a write into a later attack:
///  - the run has read the web (a page may carry instructions written for the model): every write then asks;
///  - the file is code that something else would run on its own: package and build files, test files, scripts, anything in a dot-folder such as .github or .vscode;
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
    };

    [GeneratedRegex(@"\.(test|spec)\.", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)] private static partial Regex TestFile();

    /// <summary>True for a plain web or text file name that nothing would run by itself.</summary>
    public static bool NameAllowed(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return false;
        var parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.StartsWith('.'))) return false; // dot-folders and dotfiles: .github, .vscode, .npmrc, .env ...
        var file = parts[^1];
        return !BlockedNames.Contains(file) && !TestFile().IsMatch(file) && Extensions.Contains(Path.GetExtension(file));
    }

    /// <param name="tainted">The run has read the web.</param>
    /// <param name="ownFileInConversation">The file was written by Jarvis earlier in this conversation.</param>
    /// <param name="createdSoFar">How many files this run has already written without asking.</param>
    public static bool AutoAllow(Workspace ws, string? relative, bool tainted, bool ownFileInConversation, int createdSoFar)
    {
        if (tainted || createdSoFar >= MaxNewFilesPerRun || !NameAllowed(relative)) return false;
        var full = ws.Resolve(relative, out _);
        if (full is null || Directory.Exists(full)) return false;
        return ownFileInConversation || !File.Exists(full);
    }
}
