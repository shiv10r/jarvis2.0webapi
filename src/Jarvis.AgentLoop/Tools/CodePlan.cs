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
                if (kind == "npm_test") AddScripts(plan, Path.Combine(dir, "package.json"));
                if (kind == "dotnet_test") AddProjects(plan, dir);
            }
        }
        catch { plan["note"] = "could not read the plan"; }
        plan["warning"] = "Runs this project's own code with your user rights and network access. Not a sandbox.";
        return plan.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void AddScripts(JsonObject plan, string packageJson)
    {
        if (!File.Exists(packageJson) || new FileInfo(packageJson).Length > 64_000) { plan["scripts"] = "(no readable package.json)"; return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(packageJson));
        var scripts = new JsonObject();
        if (doc.RootElement.TryGetProperty("scripts", out var s) && s.ValueKind == JsonValueKind.Object)
            foreach (var name in new[] { "pretest", "test", "posttest" })
                if (s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    var text = v.GetString() ?? "";
                    scripts[name] = text.Length > MaxScriptChars ? text[..MaxScriptChars] + "…" : text;
                }
        plan["scripts"] = scripts;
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
