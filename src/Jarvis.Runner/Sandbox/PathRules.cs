namespace Jarvis.Runner.Sandbox;

public enum PathClass { Ok, Git, Secret, SelfModify }

/// <summary>Classifies a workspace-relative path (forward slashes) for read/write/delete policy.</summary>
public static class PathRules
{
    private static readonly string[] SelfDirs = [".github", ".claude", ".husky"];
    private static readonly string[] SelfFiles =
        ["CLAUDE.md", "AGENTS.md", "jv-allow.json", ".gitattributes", ".gitmodules", "render.yaml", "vercel.json", "netlify.toml"];
    private static readonly string[] KeyExtensions = [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".ppk"];
    private static readonly string[] KeyNames =
        ["id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", ".npmrc", ".netrc", ".pypirc", "credentials", "secrets.json"];

    public static PathClass Classify(string relative)
    {
        var segs = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segs.Any(s => s.Equals(".git", StringComparison.OrdinalIgnoreCase))) return PathClass.Git;
        if (segs.Length == 0) return PathClass.Ok;
        var name = segs[^1];
        if (segs.Any(IsSecretName) || segs.Any(s => s.Equals(".ssh", StringComparison.OrdinalIgnoreCase)))
            return PathClass.Secret;
        if (SelfDirs.Any(d => segs[0].Equals(d, StringComparison.OrdinalIgnoreCase))) return PathClass.SelfModify;
        if (SelfFiles.Any(f => name.Equals(f, StringComparison.OrdinalIgnoreCase))) return PathClass.SelfModify;
        for (var i = 0; i + 1 < segs.Length; i++)
        {
            if (segs[i].Equals("Jarvis.Agent", StringComparison.OrdinalIgnoreCase)
                && segs[i + 1].Equals("Policy", StringComparison.OrdinalIgnoreCase)) return PathClass.SelfModify;
        }
        return PathClass.Ok;
    }

    public static bool IsSecretName(string name) =>
        name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)
        || KeyNames.Any(k => name.Equals(k, StringComparison.OrdinalIgnoreCase))
        || KeyExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}
