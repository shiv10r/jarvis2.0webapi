using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

/// <summary>RFC 7807 problem+json with a stable code (api-routes.md).</summary>
public static class Problems
{
    public static IResult Make(HttpContext ctx, int status, string code, string title, string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null, int? retryAfterSeconds = null)
    {
        if (retryAfterSeconds is { } r) ctx.Response.Headers.RetryAfter = r.ToString();
        return Results.Json(new Problem("about:blank", title, status, code, ctx.TraceIdentifier, detail, errors),
            Json.Options, "application/problem+json", status);
    }

    public static IResult Validation(HttpContext ctx, string field, string message) =>
        Make(ctx, 400, "validation_failed", "Validation failed", errors: new Dictionary<string, string[]> { [field] = [message] });

    public static IResult NotFound(HttpContext ctx) => Make(ctx, 404, "not_found", "Not found");

    public static IResult Unauthenticated(HttpContext ctx) =>
        Make(ctx, 401, "unauthenticated", "Authentication required");

    public static IResult Forbidden(HttpContext ctx, string code, string title, string? detail = null) =>
        Make(ctx, 403, code, title, detail);

    public static IResult Conflict(HttpContext ctx, string code, string title, string? detail = null) =>
        Make(ctx, 409, code, title, detail);

    public static IResult Unprocessable(HttpContext ctx, string code, string title, string? detail = null) =>
        Make(ctx, 422, code, title, detail);

    public static IResult RateLimited(HttpContext ctx, int retryAfterSeconds) =>
        Make(ctx, 429, "rate_limited", "Too many requests", "Try again later.", retryAfterSeconds: retryAfterSeconds);
}
