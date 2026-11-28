using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class RunnerEndpoints
{
    public static void MapRunnerEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/runners");
        g.MapPost("/pairing-codes", IssueCode);
        g.MapPost("/pair", Pair);
        g.MapGet("/", List);
        g.MapDelete("/{id}", Revoke);
    }

    private static IResult IssueCode(HttpContext ctx, IConfiguration config, PairingStore pairing)
    {
        var caller = Authorize(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        var issued = pairing.Issue(ctx.Request.Host.ToString(), caller.DeviceId, out var retryAfter);
        return issued is null ? Problems.RateLimited(ctx, retryAfter) : Results.Json(issued, Json.Options, statusCode: 201);
    }

    private static IResult Pair(HttpContext ctx, PairRunnerRequest? body, PairingStore pairing,
        RunnerStore runners, AuditStore audit, IConfiguration config)
    {
        var errors = Validate(body);
        if (errors.Count > 0 || body is null)
            return Problems.Make(ctx, 400, "validation_failed", "Validation failed", errors: errors);
        var key = ctx.Request.Headers["X-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(key)) key = ctx.Connection.RemoteIpAddress?.ToString() ?? "anon";
        if (!pairing.TryConsume(body.Code, key, out var error, out var retryAfter))
        {
            return error switch
            {
                "rate_limited" => Problems.RateLimited(ctx, retryAfter),
                "expired" => Problems.Conflict(ctx, "conflict", "Pairing code expired"),
                _ => Problems.Validation(ctx, "code", "Pairing code is invalid")
            };
        }

        var runner = runners.Add(body.Name!, body.Os!, body.Version!);
        audit.Add(AuditStore.Entry("pairing", new AuditActor("device", key), "paired runner " + runner.Name));
        return Results.Json(new PairRunnerResponse(runner.Id, runners.TokenFor(runner.Id)!), Json.Options,
            statusCode: 201);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, RunnerStore runners,
        int limit = 20, string? cursor = null)
    {
        if (Authorize(ctx, config) is null) return Problems.Unauthenticated(ctx);
        return Paging.Page(ctx, runners.List(), limit, cursor);
    }

    private static IResult Revoke(HttpContext ctx, string id, IConfiguration config, RunnerStore runners,
        AuditStore audit)
    {
        var caller = Authorize(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        var runner = runners.Get(id);
        if (runner is null) return Problems.NotFound(ctx);
        runners.Revoke(id);
        audit.Add(AuditStore.Entry("delete", new AuditActor("user", caller.UserId),
            "revoked runner " + runner.Name));
        return Results.NoContent();
    }

    private static Caller? Authorize(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        return caller is { IsDemo: false } ? caller : null;
    }

    private static Dictionary<string, string[]> Validate(PairRunnerRequest? b)
    {
        var e = new Dictionary<string, string[]>();
        if (b is null) { e["body"] = ["body is required"]; return e; }
        if (b.Code is null || b.Code.Length != 6 || !b.Code.All(char.IsAsciiDigit))
            e["code"] = ["code must be six digits"];
        if (string.IsNullOrWhiteSpace(b.Name)) e["name"] = ["name is required"];
        if (string.IsNullOrWhiteSpace(b.Os)) e["os"] = ["os is required"];
        if (string.IsNullOrWhiteSpace(b.Version)) e["version"] = ["version is required"];
        return e;
    }
}
