using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// What the approval card shows for code.test: the real command, the folder it runs in, and what the project would actually execute
/// (the npm scripts or the test projects), so the person approves the real thing and not just the word "npm_test".
/// </summary>
public static class CodePlan
{
    private const int MaxScriptChars = 200;

    private const int MaxFileBytes = 64_000;

    public static string Describe(Workspace ws, string argsJson)
    {
        var plan = new JsonObject();
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var kind = doc.RootElement.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            var rel = doc.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            var dir = ws.Root;
            if (!string.IsNullOrWhiteSpace(rel) && rel != ".") dir = ws.Resolve(rel, out _) ?? "";
            plan["kind"] = kind;
            plan["folder"] = dir.Length == 0 ? "(refused)" : Path.GetRelativePath(ws.Root, dir).Replace('\\', '/');
            plan["will_run"] = kind switch { "dotnet_test" => "dotnet test --nologo", "npm_test" => "npm test", "node_test" => "node --test", _ => "(refused)" };
            if (dir.Length > 0 && Directory.Exists(dir))
            {
                if (kind == "npm_test") AddScripts(plan, ws, Path.Combine(dir, "package.json"));
                if (kind == "dotnet_test") AddProjects(plan, dir);
            }
        }
        catch { plan["note"] = "could not read the plan"; }
        plan["warning"] = "Runs this project's own code with your user rights and network access. Not a sandbox.";
        return plan.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void AddScripts(JsonObject plan, Workspace ws, string packageJson)
    {
        var text = ReadSmallFile(ws, packageJson);
        if (text is null) { plan["scripts"] = "(no readable package.json)"; return; }
        using var doc = JsonDocument.Parse(text);
        var scripts = new JsonObject();
        if (doc.RootElement.TryGetProperty("scripts", out var s) && s.ValueKind == JsonValueKind.Object)
            foreach (var name in new[] { "pretest", "test", "posttest" })
                if (s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    var script = v.GetString() ?? "";
                    scripts[name] = script.Length > MaxScriptChars ? script[..MaxScriptChars] + "…" : script;
                }
        plan["scripts"] = scripts;
    }

    /// <summary>Reads a file only if it is a plain file inside the workspace (no link) and at most 64 KB; reads the bytes through a bounded stream, never trusting a reported length.</summary>
    private static string? ReadSmallFile(Workspace ws, string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null || !ws.IsInside(Path.GetFullPath(path))) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[MaxFileBytes + 1];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
            return read > MaxFileBytes ? null : System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch { return null; }
    }

    private static void AddProjects(JsonObject plan, string dir)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var projects = Directory.EnumerateFiles(dir, "*.csproj", opts).Take(20).Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).ToArray();
        plan["projects"] = new JsonArray(projects.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        var extras = new[] { "Directory.Build.props", "Directory.Build.targets", "global.json", "nuget.config" }.Where(n => File.Exists(Path.Combine(dir, n))).ToArray();
        if (extras.Length > 0) plan["also_runs_build_files"] = new JsonArray(extras.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
    }
}
