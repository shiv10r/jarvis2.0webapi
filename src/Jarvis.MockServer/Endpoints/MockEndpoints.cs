using System.Text.Json;
using Jarvis.MockServer.Services;

namespace Jarvis.MockServer.Endpoints;

public static class MockEndpoints
{
    public static void MapMockEndpoints(this WebApplication app)
    {
        app.MapGet("/health", HandleHealth);
        app.MapGet("/api/v1/health", HandleHealth);
        app.MapPost("/api/v1/runs", HandleCreateRun);
        app.MapGet("/api/v1/runs/{id}", HandleGetRun);
        app.MapGet("/api/v1/runs/{id}/events", HandleGetEvents);
        app.MapPost("/api/v1/runs/{id}/stop", HandleStopRun);
        app.MapPost("/api/v1/runs/{id}/undo", HandleUndo);
        app.MapPost("/api/v1/approvals/{id}/decision", HandleDecision);
    }

    private static IResult HandleHealth(HttpContext ctx, ScenarioRepository repo)
    {
        var scenario = repo.MatchRequest("GET", "/api/v1/health");
        if (scenario?.Response.ResponseDelayMs is > 0) Thread.Sleep(scenario.Response.ResponseDelayMs.Value);
        if (scenario?.Response.Body is { } body && body.ValueKind == JsonValueKind.Object)
            return Results.Json(JsonSerializer.Deserialize<object>(body.GetRawText(), JsonOpts.Read), JsonOpts.Write);
        return Results.Ok(new { status = "ok", version = "0.1.0+mock", environment = "mock", time = DateTimeOffset.UtcNow });
    }

    private static async Task<IResult> HandleCreateRun(HttpContext ctx, ScenarioRepository repo, ScenarioRunner runner)
    {
        var speed = ParseSpeed(ctx);
        var requested = ctx.Request.Headers["X-Mock-Scenario"].FirstOrDefault();
        ScenarioFile? scenario = !string.IsNullOrWhiteSpace(requested) ? repo.FindByName(requested) : null;
        if (scenario is null)
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
            scenario = MatchByText(repo, TryGetText(doc.RootElement));
        }
        scenario ??= repo.FindByName("ask-simple");
        if (scenario is null) return Problem(ctx, 404, "not_found", "No scenario");
        var alt = MatchAlternate(scenario, ctx);
        if (alt is not null)
            return Results.Json(JsonSerializer.Deserialize<object>((alt.Body ?? default).GetRawText(), JsonOpts.Read), JsonOpts.Write, statusCode: alt.Status);
        var (_, _, bodyObj) = runner.StartRun(scenario, speed);
        return Results.Json(bodyObj, JsonOpts.Write, statusCode: scenario.Response.Status == 0 ? 202 : scenario.Response.Status);
    }

    private static ScenarioResponse? MatchAlternate(ScenarioFile scenario, HttpContext ctx)
    {
        if (scenario.AlternateResponses is null) return null;
        foreach (var alt in scenario.AlternateResponses)
        {
            var ok = true;
            if (alt.When.Headers is not null)
            {
                foreach (var kv in alt.When.Headers)
                {
                    var actual = ctx.Request.Headers[kv.Key].FirstOrDefault();
                    if (!string.Equals(actual, kv.Value, StringComparison.OrdinalIgnoreCase)) { ok = false; break; }
                }
            }
            if (ok) return alt.Response;
        }
        return null;
    }

    private static ScenarioFile? MatchByText(ScenarioRepository repo, string? text)
    {
        var lower = text?.ToLowerInvariant() ?? "";
        var postRuns = repo.All.Where(x => x.Request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase)
            && x.Request.Path.Equals("/api/v1/runs", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var s in postRuns)
        {
            var contains = s.Match?.TextContains;
            if (contains is not null && contains.Any(c => lower.Contains(c.ToLowerInvariant()))) return s;
        }
        return postRuns.FirstOrDefault(x => x.Name == "ask-simple") ?? postRuns.FirstOrDefault();
    }

    private static string? TryGetText(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("input", out var input)
            && input.ValueKind == JsonValueKind.Object && input.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
            return t.GetString();
        return null;
    }

    private static IResult HandleGetRun(HttpContext ctx, string id, ScenarioRunner runner)
    {
        var session = runner.Get(id);
        if (session is null) return Problem(ctx, 404, "not_found", "Not found");
        var s = session.Scenario;
        var mode = s.Response.Body?.ValueKind == JsonValueKind.Object && s.Response.Body.Value.TryGetProperty("mode", out var m) ? m.GetString() : "code";
        return Results.Ok(new { id, projectId = "prj_web", mode, status = session.IsStopped ? "cancelled" : "running", title = s.Name, createdAt = DateTimeOffset.UtcNow, endedAt = (DateTimeOffset?)null, usage = (object?)null, plan = (object?)null, steps = Array.Empty<object>(), branch = (string?)null });
    }

    private static IResult HandleGetEvents(HttpContext ctx, string id, ScenarioRunner runner, int afterSeq = 0, int limit = 500)
    {
        var session = runner.Get(id);
        if (session is null) return Problem(ctx, 404, "not_found", "Not found");
        var items = session.EventsAfter(afterSeq).Take(Math.Clamp(limit, 1, 500)).ToList();
        return Results.Ok(new { items, nextSeq = items.Count > 0 ? items[^1].Seq : afterSeq });
    }

    private static IResult HandleStopRun(HttpContext ctx, string id, ScenarioRunner runner)
    {
        var session = runner.Get(id);
        if (session is null) return Problem(ctx, 404, "not_found", "Not found");
        session.SignalStop("button");
        return Results.Accepted(value: new { status = "cancelling" });
    }

    private static IResult HandleUndo(HttpContext ctx, string id, ScenarioRepository repo, ScenarioRunner runner)
    {
        var scenario = repo.MatchRequest("POST", $"/api/v1/runs/{id}/undo");
        if (scenario is null) return Problem(ctx, 404, "not_found", "No undo scenario");
        var (_, _, bodyObj) = runner.StartRun(scenario, ParseSpeed(ctx));
        return Results.Json(bodyObj, JsonOpts.Write, statusCode: scenario.Response.Status == 0 ? 202 : scenario.Response.Status);
    }

    private static async Task<IResult> HandleDecision(HttpContext ctx, string id, ScenarioRunner runner)
    {
        using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
        foreach (var s in runner.ActiveRuns())
        {
            var result = await s.SubmitDecision(id, doc.RootElement.Clone());
            if (!result.Handled) continue;
            return Results.Json(result.Body, JsonOpts.Write, statusCode: result.StatusCode);
        }
        return Problem(ctx, 404, "not_found", "Approval not found");
    }

    private static double ParseSpeed(HttpContext ctx)
    {
        var h = ctx.Request.Headers["X-Mock-Speed"].FirstOrDefault();
        return double.TryParse(h, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1;
    }

    private static IResult Problem(HttpContext ctx, int status, string code, string title) =>
        Results.Json(new { type = "about:blank", title, status, code, traceId = ctx.TraceIdentifier }, JsonOpts.Write, "application/problem+json", status);
}
