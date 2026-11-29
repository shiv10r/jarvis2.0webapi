namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// The only way tools touch the file system: every path is resolved inside one workspace root. Rejects absolute paths,
/// "..", links that leave the root (symlinks and junctions on any segment), device names and secret-looking files.
/// </summary>
public sealed class Workspace(string root)
{
    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    private static readonly string[] SecretNames = [".env", "id_rsa", "id_ed25519", ".npmrc", ".netrc", "credentials", "secrets.json", "appsettings.secrets.json"];
    private static readonly string[] SecretExtensions = [".pem", ".key", ".pfx", ".p12", ".kdbx"];
    // Every Windows device name, including the numbered ports (also their superscript forms) and the console handles.
    private static readonly string[] DeviceNames = ["con", "prn", "aux", "nul", "conin$", "conout$", "clock$",
        .. Enumerable.Range(0, 10).Select(i => "com" + i), .. Enumerable.Range(0, 10).Select(i => "lpt" + i),
        "com¹", "com²", "com³", "lpt¹", "lpt²", "lpt³"];

    // Folders that hold credentials or local tool state: never readable or writable through the agent.
    private static readonly string[] ProtectedFolders = [".git", ".ssh", ".aws", ".azure", ".gnupg", ".kube", ".docker", ".config"];

    /// <summary>Returns the full path, or null with a short reason code (never echoes the input path).</summary>
    public string? Resolve(string? relative, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(relative)) { reason = "path_required"; return null; }
        if (relative.Contains('\0') || relative.Length > 400) { reason = "path_invalid"; return null; }
        var norm = relative.Replace('\\', '/');
        if (Path.IsPathRooted(norm) || norm.StartsWith('/') || norm.Contains(':')) { reason = "path_absolute"; return null; }

        var segments = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var s in segments)
        {
            if (s == "..") { reason = "path_escape"; return null; }
            var trimmed = s.TrimEnd('.', ' ');
            if (trimmed.Length != s.Length) { reason = "path_invalid"; return null; } // trailing dot or space is a Windows alias
            if (DeviceNames.Contains(Path.GetFileNameWithoutExtension(s).ToLowerInvariant())) { reason = "path_invalid"; return null; }
            // A Windows 8.3 short name (ENV~1 for .env, GIT~1 for .git) would slip past the name checks below: refuse any "~digit" segment.
            if (System.Text.RegularExpressions.Regex.IsMatch(s, @"~\d", System.Text.RegularExpressions.RegexOptions.NonBacktracking)) { reason = "path_invalid"; return null; }
            if (ProtectedFolders.Contains(s, StringComparer.OrdinalIgnoreCase)) { reason = "path_protected"; return null; }
            if (IsSecretName(s)) { reason = "path_secret"; return null; }
        }

        var full = Path.GetFullPath(Path.Combine(Root, string.Join('/', segments)));
        if (!IsInside(full)) { reason = "path_escape"; return null; }

        // Walk every existing segment: a link anywhere on the way could point outside the root.
        var cur = Root;
        foreach (var s in segments)
        {
            cur = Path.Combine(cur, s);
            if (!File.Exists(cur) && !Directory.Exists(cur)) break;
            if (new FileInfo(cur).Attributes.HasFlag(FileAttributes.ReparsePoint)) { reason = "path_link"; return null; }
        }
        return full;
    }

    public bool IsInside(string full) =>
        full.Equals(Root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>False for names the agent must never see in listings or searches: secrets, credential folders and 8.3 short names.</summary>
    public static bool IsVisibleName(string name) =>
        !IsSecretName(name) && !ProtectedFolders.Contains(name, StringComparer.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(name, @"~\d", System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    public static bool IsSecretName(string name)
    {
        var n = name.ToLowerInvariant();
        return SecretNames.Any(s => n == s || n.StartsWith(s + ".")) || SecretExtensions.Any(n.EndsWith) || n.StartsWith(".env");
    }
}
