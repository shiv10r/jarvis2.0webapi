using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class RunControlEndpoints
{
    private static readonly string[] Reasons = ["voice", "button", "barge_in"];

    public static void MapRunControlEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/runs");
        g.MapPost("/{id}/stop", Stop);
        g.MapPost("/{id}/undo", Undo);
    }

    private static IResult Stop(HttpContext ctx, string id, StopRunRequest? body, IConfiguration config,
        RunStore runs, AuditStore audit, IRunDriver driver)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        var reason = body?.Reason ?? "button";
        if (!Reasons.Contains(reason, StringComparer.Ordinal))
            return Problems.Validation(ctx, "reason", "reason must be voice, button or barge_in");
        var run = runs.Get(id);
        if (run is null || !runs.CanSee(id, caller.UserId, caller.IsOwner)) return Problems.NotFound(ctx);
        if (RunStatus.IsTerminal(run.Status))
            return Problems.Conflict(ctx, "run_not_active", "Run has already ended");
        if (!runs.Cancel(id)) return Problems.Conflict(ctx, "run_not_active", "Run has already ended");
        driver.Stop(id); // cancels the agent loop if one is running
        audit.Add(AuditStore.Entry("stop", new AuditActor("user", caller.UserId), "stopped run: " + reason, id));
        return Results.Json(new StopRunResponse("cancelling"), Json.Options, statusCode: 202);
    }

    private static IResult Undo(HttpContext ctx, string id, UndoRunRequest? body, IConfiguration config,
        RunStore runs, AuditStore audit)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (body?.StepId == "") return Problems.Validation(ctx, "stepId", "stepId cannot be empty");
        var run = runs.Get(id);
        if (run is null) return Problems.NotFound(ctx);
        var target = body?.StepId is null
            ? run.Steps.LastOrDefault(s => s.Snapshot is not null)
            : run.Steps.FirstOrDefault(s => s.StepId == body.StepId);
        if (target is null)
            return body?.StepId is null
                ? Problems.Conflict(ctx, "conflict", "No step has a snapshot")
                : Problems.NotFound(ctx);
        if (target.Snapshot is null) return Problems.Conflict(ctx, "conflict", "Step has no snapshot");

        var undoId = Ids.New("stp");
        runs.UpsertStep(id, new StepUpdatedData(undoId, "succeeded", DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow, target.Snapshot, null));
        audit.Add(AuditStore.Entry("undo", new AuditActor("user", caller.UserId),
            "undid step " + target.StepId, id, restore: target.Snapshot));
        return Results.Json(new UndoRunResponse(undoId), Json.Options, statusCode: 202);
    }
}
