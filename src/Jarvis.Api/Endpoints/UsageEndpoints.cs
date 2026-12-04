using Jarvis.Api.Services;
using Jarvis.Contracts;
using Jarvis.Providers;

namespace Jarvis.Api.Endpoints;

/// <summary>GET /api/v1/usage: model calls, tokens, latency and cost since the process started, grouped by role, model and run. Owner only.</summary>
public static class UsageEndpoints
{
    public static void MapUsageEndpoints(this IEndpointRouteBuilder app) => app.MapGet("/api/v1/usage", Report);

    private static IResult Report(HttpContext ctx, IConfiguration config, UsageLedger ledger)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo || !caller.IsOwner) return Problems.Forbidden(ctx, "forbidden", "Only the owner can see usage");
        return Results.Json(UsageReport.Build(ledger.Recent()), Json.Options);
    }
}
