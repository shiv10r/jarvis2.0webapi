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
}
