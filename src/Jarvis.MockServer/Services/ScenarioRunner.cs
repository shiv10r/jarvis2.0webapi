using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.MockServer.Services;

public sealed class ScenarioRunner
{
    private readonly ScenarioRepository _repo;
    private readonly IHubContext<Hubs.AgentHub> _hub;
    private readonly ConcurrentDictionary<string, RunSession> _runs = new();

    public ScenarioRunner(ScenarioRepository repo, IHubContext<Hubs.AgentHub> hub)
    {
        _repo = repo;
        _hub = hub;
    }

    public RunSession? Get(string runId) => _runs.TryGetValue(runId, out var s) ? s : null;

    public (ScenarioFile scenario, RunSession session, object responseBody) StartRun(ScenarioFile scenario, double speed)
    {
        var runId = scenario.Response.Body is { } b && b.ValueKind == JsonValueKind.Object && b.TryGetProperty("runId", out var rid)
            ? rid.GetString() ?? NewRunId()
            : NewRunId();
        runId = EnsureUnique(runId);
        var session = new RunSession(runId, scenario, _hub, speed);
        _runs[runId] = session;
        session.Start();
        var body = BuildResponseBody(scenario, runId);
        return (scenario, session, body);
    }

    public object BuildResponseBody(ScenarioFile scenario, string runId)
    {
        if (scenario.Response.Body is not { } b || b.ValueKind != JsonValueKind.Object)
            return new { runId };
        var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(b.GetRawText(), JsonOpts.Read) ?? [];
        dict["runId"] = runId;
        if (dict.ContainsKey("hubGroup")) dict["hubGroup"] = "run:" + runId;
        return dict;
    }

    public IEnumerable<RunSession> ActiveRuns() => _runs.Values;

    private string EnsureUnique(string runId)
    {
        if (!_runs.ContainsKey(runId)) return runId;
        var i = 2;
        while (_runs.ContainsKey(runId + "_" + i)) i++;
        return runId + "_" + i;
    }

    private static string NewRunId() => "run_" + Guid.NewGuid().ToString("N")[..8];
}
