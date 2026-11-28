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
    private static readonly string[] DeviceNames = ["con", "prn", "aux", "nul", "com1", "com2", "com3", "lpt1", "lpt2", "lpt3"];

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
            if (s.Equals(".git", StringComparison.OrdinalIgnoreCase)) { reason = "path_protected"; return null; }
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

    public static bool IsSecretName(string name)
    {
        var n = name.ToLowerInvariant();
        return SecretNames.Any(s => n == s || n.StartsWith(s + ".")) || SecretExtensions.Any(n.EndsWith) || n.StartsWith(".env");
    }
}
