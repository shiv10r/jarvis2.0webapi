using Jarvis.AgentLoop.Tools;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

/// <summary>The person can always see and delete what Jarvis remembers about them. Owner only.</summary>
public static class MemoryEndpoints
{
    public static void MapMemoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/memory", List);
        app.MapDelete("/api/v1/memory/{id}", Delete);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, MemoryBook notes)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo || !caller.IsOwner) return Problems.Forbidden(ctx, "forbidden", "Only the owner can see memory");
        return Results.Json(new { items = notes.List(caller.UserId) }, Json.Options);
    }

    private static IResult Delete(string id, HttpContext ctx, IConfiguration config, MemoryBook notes, AuditStore audit)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo || !caller.IsOwner) return Problems.Forbidden(ctx, "forbidden", "Only the owner can delete memory");
        if (!notes.Forget(caller.UserId, id)) return Problems.NotFound(ctx);
        audit.Add(AuditStore.Entry("delete", new AuditActor("user", caller.UserId), "deleted a remembered note"));
        return Results.NoContent();
    }
}
