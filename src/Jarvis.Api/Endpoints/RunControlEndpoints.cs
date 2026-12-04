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
        g.MapPost("/{id}/retry", Retry);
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

    /// <summary>Continues a failed or stopped build run in a new run: finished steps are kept, the rest runs again.</summary>
    private static IResult Retry(HttpContext ctx, string id, IConfiguration config, RunStore runs, IRunDriver driver,
        Jarvis.AgentLoop.Workflows.IWorkflowStore workflows, AuditStore audit, RateGate gate)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "forbidden", "Demo callers cannot build");
        var run = runs.Get(id);
        var state = workflows.Load(id);
        // A run cut off by a restart is no longer listed; its saved state remembers who started it.
        if (run is null && !(state is not null && caller.IsOwner && state.Owner == caller.UserId)) return Problems.NotFound(ctx);
        if (run is not null && !runs.CanSee(id, caller.UserId, caller.IsOwner)) return Problems.NotFound(ctx);
        if (run is not null && run.Status is not (RunStatus.Failed or RunStatus.Cancelled)) return Problems.Conflict(ctx, "run_not_retryable", "Only a failed or stopped run can be continued");
        if (state is null) return Problems.Conflict(ctx, "run_not_retryable", "This run has no saved plan");
        // Continuing starts another run that calls a model, so it counts against the same limit as starting one.
        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("run:" + caller.UserId, config.GetValue("Jarvis:RunsPerMinute", 30), TimeSpan.FromMinutes(1), out var wait))
            return Problems.RateLimited(ctx, wait);
        if (state.ContinuedBy is not null || !runs.TryClaimRetry(id)) return Problems.Conflict(ctx, "run_not_retryable", "This run has already been continued");
        var next = runs.Create(new CreateRunRequest(null, run?.ProjectId, "build", new RunInput("text", state.Goal)));
        runs.SetOwner(next.Id, caller.UserId, false);
        if (runs.ConversationOf(id) is { } conversation) runs.SetConversation(next.Id, conversation);
        workflows.Save(state.ContinueAs(next.Id));
        state.ContinuedBy = next.Id;
        workflows.Save(state);
        audit.Add(AuditStore.Entry("run", new AuditActor("user", caller.UserId), "continued run " + id, next.Id));
        driver.Start(next.Id, state.Goal);
        return Results.Json(new CreateRunResponse(next.Id, RunStatus.Queued, "build", "run:" + next.Id), Json.Options, statusCode: 202);
    }

    private static IResult Undo(HttpContext ctx, string id, UndoRunRequest? body, IConfiguration config,
        RunStore runs, AuditStore audit, Jarvis.AgentLoop.Tools.UndoStore undo, Jarvis.AgentLoop.Tools.Workspace workspace,
        Microsoft.AspNetCore.SignalR.IHubContext<Jarvis.Api.Hubs.AgentHub> hub)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (body?.StepId == "") return Problems.Validation(ctx, "stepId", "stepId cannot be empty");
        // "Not found" and "not yours" look the same. Undo changes files, so a demo caller can never use it.
        var run = runs.Get(id);
        if (run is null || caller.IsDemo || !runs.CanSee(id, caller.UserId, caller.IsOwner)) return Problems.NotFound(ctx);
        var target = body?.StepId is null
            ? run.Steps.LastOrDefault(s => s.Snapshot is not null && s.Status != "undone")
            : run.Steps.FirstOrDefault(s => s.StepId == body.StepId);
        if (target is null)
            return body?.StepId is null
                ? Problems.Conflict(ctx, "conflict", "No step has a snapshot")
                : Problems.NotFound(ctx);
        if (target.Snapshot is null) return Problems.Conflict(ctx, "conflict", "Step has no snapshot");

        var now = DateTimeOffset.UtcNow;
        StepUpdatedData changed;
        if (target.Snapshot.Kind == "files")
        {
            if (!RunStatus.IsTerminal(run.Status)) return Problems.Conflict(ctx, "run_active", "Stop the run before undoing");
            var result = undo.Restore(workspace, target.Snapshot.Ref);
            if (result == Jarvis.AgentLoop.Tools.UndoResult.ChangedSince) return Problems.Conflict(ctx, "changed_since", "The file changed after Jarvis wrote it, so it was left alone");
            if (result != Jarvis.AgentLoop.Tools.UndoResult.Restored) return Problems.Conflict(ctx, "snapshot_gone", "This change can no longer be undone");
            changed = target with { Status = "undone", EndedAt = now };
        }
        else changed = new StepUpdatedData(Ids.New("stp"), "succeeded", now, now, target.Snapshot, null);

        runs.UpsertStep(id, changed);
        if (runs.Append(id, "plan.step.updated", changed) is { } env)
            _ = hub.Clients.Group(Jarvis.Api.Hubs.AgentHub.Group(id)).SendCoreAsync("event", [env]);
        audit.Add(AuditStore.Entry("undo", new AuditActor("user", caller.UserId),
            "undid step " + target.StepId, id, restore: target.Snapshot));
        return Results.Json(new UndoRunResponse(changed.StepId), Json.Options, statusCode: 202);
    }
}
