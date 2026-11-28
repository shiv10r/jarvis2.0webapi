using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

/// <summary>RFC 7807 problem+json with a stable code (api-routes.md).</summary>
public static class Problems
{
    public static IResult Make(HttpContext ctx, int status, string code, string title, string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        Results.Json(new Problem("about:blank", title, status, code, ctx.TraceIdentifier, detail, errors),
            Json.Options, "application/problem+json", status);

    public static IResult NotFound(HttpContext ctx) => Make(ctx, 404, "not_found", "Not found");
}
