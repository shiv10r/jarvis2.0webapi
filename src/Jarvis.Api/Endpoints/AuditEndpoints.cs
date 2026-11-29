using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;

namespace Jarvis.Api.Endpoints;

public static class AuditEndpoints
{
    private static readonly string[] Kinds =
        ["tool_call", "approval", "policy_deny", "login", "pairing", "delete", "stop", "undo"];

    public static void MapAuditEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/audit", Handle);

    private static IResult Handle(HttpContext ctx, IConfiguration config, AuditStore audit,
        string? runId = null, string? kind = null, int limit = 20, string? cursor = null)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (kind is not null && !Kinds.Contains(kind, StringComparer.Ordinal))
            return Problems.Validation(ctx, "kind", "unknown audit kind");
        return Paging.Page(ctx, audit.List(runId, kind), limit, cursor);
    }
}
