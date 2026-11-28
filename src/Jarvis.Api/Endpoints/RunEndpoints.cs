using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class RunEndpoints
{
    private static readonly string[] Modes = ["ask", "code", "build"];

    public static void MapRunEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/runs");
        g.MapPost("/", Create);
        g.MapGet("/{id}", Get);
        g.MapGet("/{id}/events", Events);
        g.MapPost("/{id}/stop", (HttpContext ctx, string id, RunStore store, IRunDriver driver) =>
            store.Get(id) is null ? Problems.NotFound(ctx) : Results.Ok(new { stopped = driver.Stop(id) }));
    }

    private static IResult Create(HttpContext ctx, CreateRunRequest? body, RunStore store, IRunDriver driver)
    {
        var errors = Validate(body);
        if (errors.Count > 0)
            return Problems.Make(ctx, 400, "validation_failed", "Validation failed", errors: errors);
        var run = store.Create(body!);
        driver.Start(run.Id, body!.Input!.Text);
        return Results.Json(new CreateRunResponse(run.Id, RunStatus.Queued, run.Mode, "run:" + run.Id),
            Json.Options, statusCode: 202);
    }

    private static IResult Get(HttpContext ctx, string id, RunStore store) =>
        store.Get(id) is { } d ? Results.Ok(d) : Problems.NotFound(ctx);

    private static IResult Events(HttpContext ctx, string id, RunStore store, int afterSeq = 0, int limit = 500)
    {
        if (store.Get(id) is null) return Problems.NotFound(ctx);
        var items = store.EventsAfter(id, afterSeq).Take(Math.Clamp(limit, 1, 500)).ToList();
        return Results.Ok(new EventsPage(items, items.Count > 0 ? items[^1].Seq : afterSeq));
    }

    private static Dictionary<string, string[]> Validate(CreateRunRequest? b)
    {
        var e = new Dictionary<string, string[]>();
        if (b?.Input is null) { e["input"] = ["input is required"]; return e; }
        if (b.Input.Kind is not ("text" or "voice")) e["input.kind"] = ["must be text or voice"];
        else if (b.Input.Kind == "text" && string.IsNullOrWhiteSpace(b.Input.Text)) e["input.text"] = ["text is required"];
        else if (b.Input.Kind == "voice" && string.IsNullOrWhiteSpace(b.Input.UtteranceId)) e["input.utteranceId"] = ["utteranceId is required"];
        if (b.Mode is not null && !Modes.Contains(b.Mode)) e["mode"] = ["must be ask, code or build"];
        return e;
    }
}
