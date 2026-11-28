using System.Text.Json;

namespace Jarvis.MockServer.Services;

public sealed class ScenarioRepository
{
    private readonly List<ScenarioFile> _scenarios = [];
    private readonly string _scenariosDir;

    public ScenarioRepository(string contentRoot)
    {
        _scenariosDir = ResolveScenariosDir(contentRoot);
        foreach (var file in Directory.GetFiles(_scenariosDir, "*.json").OrderBy(x => x))
        {
            var json = File.ReadAllText(file);
            var scenario = JsonSerializer.Deserialize<ScenarioFile>(json, JsonOpts.Read);
            if (scenario is not null) _scenarios.Add(Normalize(scenario));
        }
    }

    public IReadOnlyList<ScenarioFile> All => _scenarios;

    public ScenarioFile? FindByName(string name) =>
        _scenarios.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

    public ScenarioFile? MatchPostRun(string? text)
    {
        var lower = text?.ToLowerInvariant() ?? "";
        foreach (var s in _scenarios.Where(x => x.Request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase)
            && x.Request.Path.Equals("/api/v1/runs", StringComparison.OrdinalIgnoreCase)))
        {
            var contains = s.Match?.TextContains;
            if (contains is null || contains.Count == 0) continue;
            if (contains.Any(c => lower.Contains(c.ToLowerInvariant()))) return s;
        }
        return _scenarios.FirstOrDefault(x => x.Name == "ask-simple");
    }

    public ScenarioFile? MatchRequest(string method, string path)
    {
        return _scenarios.FirstOrDefault(x =>
            x.Request.Method.Equals(method, StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormPath(x.Request.Path), NormPath(path), StringComparison.OrdinalIgnoreCase));
    }

    public string ScenariosDir => _scenariosDir;

    private static string NormPath(string p) => "/" + p.Trim('/');

    private static string ResolveScenariosDir(string contentRoot)
    {
        var cur = new DirectoryInfo(contentRoot);
        for (var i = 0; i < 8 && cur is not null; i++, cur = cur.Parent)
        {
            var candidate = Path.Combine(cur.FullName, "fixtures", "scenarios");
            if (Directory.Exists(candidate)) return candidate;
        }
        var fallback = Path.Combine(contentRoot, "fixtures", "scenarios");
        if (Directory.Exists(fallback)) return fallback;
        throw new DirectoryNotFoundException("fixtures/scenarios not found from " + contentRoot);
    }

    private ScenarioFile Normalize(ScenarioFile scenario)
    {
        ResolveRefs(scenario);
        return scenario;
    }

    private void ResolveRefs(ScenarioFile scenario)
    {
        foreach (var step in scenario.Timeline) ResolveStep(step);
        foreach (var branch in scenario.Branches.Values)
            foreach (var step in branch) ResolveStep(step);
    }

    private void ResolveStep(TimelineStep step)
    {
        if (step.Event?.Data.ValueKind == JsonValueKind.Object && step.Event.Data.TryGetProperty("$ref", out var r))
        {
            var rel = r.GetString();
            if (!string.IsNullOrWhiteSpace(rel))
            {
                var full = Path.Combine(_scenariosDir, rel.Replace('/', Path.DirectorySeparatorChar));
                var json = File.ReadAllText(full);
                step.Event.Data = JsonSerializer.Deserialize<JsonElement>(json, JsonOpts.Read);
            }
        }
    }
}

public static class JsonOpts
{
    public static readonly JsonSerializerOptions Read = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
    public static readonly JsonSerializerOptions Write = new(JsonSerializerDefaults.Web);
}
