using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class RunEndpoints
{
    private const int MaxTextChars = 4000; // also bounds the work any parser does on one request
    private static readonly string[] Modes = ["ask", "code", "build", "owner", "demo"];

    public static void MapRunEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/runs");
        g.MapPost("/", Create);
        g.MapGet("/", List);
        g.MapGet("/{id}", Get);
        g.MapGet("/{id}/events", Events);
    }

    private static IResult Create(HttpContext ctx, CreateRunRequest? body, IConfiguration config, RunStore store,
        IRunDriver driver, ProjectStore projects, RunnerStore runners, RateGate gate)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        // Each run can call a paid model, so starting runs is rate limited per caller. The mock environment (tests, fixtures) is exempt.
        if ((config["Jarvis:Environment"] ?? "mock") != "mock")
        {
            var limit = caller.IsDemo ? config.GetValue("Jarvis:DemoRunsPerMinute", 5) : config.GetValue("Jarvis:RunsPerMinute", 30);
            if (!gate.TryTake("run:" + caller.UserId, limit, TimeSpan.FromMinutes(1), out var retryAfter))
                return Problems.RateLimited(ctx, retryAfter);
        }
        var errors = Validate(body);
        if (errors.Count > 0)
            return Problems.Make(ctx, 400, "validation_failed", "Validation failed", errors: errors);
        var mode = body!.Mode ?? "code";
        if (mode == "owner" && caller.DeviceKind != "desktop")
            return Problems.Forbidden(ctx, "device_not_allowed", "Owner mode needs a desktop");
        if (caller.IsDemo && mode is not ("ask" or "demo"))
            return Problems.Forbidden(ctx, "mode_not_allowed", "Demo mode is limited");
        if (!caller.IsDemo && mode == "demo")
            return Problems.Forbidden(ctx, "mode_not_allowed", "Demo mode needs a demo token");
        if (body.ProjectId is { } projectId && projects.Get(projectId) is { } project &&
            !runners.IsOnline(project.RunnerId))
            return Problems.Make(ctx, 503, "runner_offline", "No runner is online");
        var run = store.Create(body);
        store.SetOwner(run.Id, caller.UserId, caller.IsDemo);
        if (!caller.IsDemo && ConversationStore.IsValidId(body.ConversationId)) store.SetConversation(run.Id, body.ConversationId!); // demo callers get no memory
        driver.Start(run.Id, body.Input?.Text);
        return Results.Json(new CreateRunResponse(run.Id, RunStatus.Queued, mode, "run:" + run.Id),
            Json.Options, statusCode: 202);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, RunStore store, string? projectId = null,
        string? status = null, int limit = 20, string? cursor = null)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (!caller.IsOwner) return Problems.Forbidden(ctx, "forbidden", "Only the owner can list runs");
        if (status is not null && !RunStatus.All.Contains(status, StringComparer.Ordinal))
            return Problems.Validation(ctx, "status", "unknown run status");
        return Paging.Page(ctx, store.List(projectId, status), limit, cursor);
    }

    private static IResult Get(HttpContext ctx, string id, IConfiguration config, RunStore store)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        // "Not found" and "not yours" look the same, so a run id cannot be probed.
        return store.Get(id) is { } d && store.CanSee(id, caller.UserId, caller.IsOwner) ? Results.Ok(d) : Problems.NotFound(ctx);
    }

    private static IResult Events(HttpContext ctx, string id, IConfiguration config, RunStore store, int afterSeq = 0, int limit = 500)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (store.Get(id) is null || !store.CanSee(id, caller.UserId, caller.IsOwner)) return Problems.NotFound(ctx);
        var items = store.EventsAfter(id, afterSeq).Take(Math.Clamp(limit, 1, 500)).ToList();
        return Results.Ok(new EventsPage(items, items.Count > 0 ? items[^1].Seq : afterSeq));
    }

    private static Dictionary<string, string[]> Validate(CreateRunRequest? b)
    {
        var e = new Dictionary<string, string[]>();
        if (b?.Input is null) { e["input"] = ["input is required"]; return e; }
        if (b.Input.Kind is not ("text" or "voice")) e["input.kind"] = ["must be text or voice"];
        else if (b.Input.Kind == "text" && string.IsNullOrWhiteSpace(b.Input.Text)) e["input.text"] = ["text is required"];
        else if (b.Input.Kind == "text" && b.Input.Text!.Length > MaxTextChars) e["input.text"] = [$"text is longer than {MaxTextChars} characters"];
        else if (b.Input.Kind == "voice" && string.IsNullOrWhiteSpace(b.Input.UtteranceId)) e["input.utteranceId"] = ["utteranceId is required"];
        if (b.Mode is not null && !Modes.Contains(b.Mode)) e["mode"] = ["must be ask, code or build"];
        return e;
    }
}
