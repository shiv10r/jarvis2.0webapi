using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class PolicyEndpoints
{
    public static void MapPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/policy", Read);
        app.MapPost("/api/v1/policy/evaluate", Evaluate);
    }

    private static IResult Read(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        return Results.Ok(new PolicyService().View(caller));
    }

    private static IResult Evaluate(HttpContext ctx, PolicyRequest? body, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "forbidden", "Demo cannot evaluate policy");
        var environment = config["Jarvis:Environment"] ?? "mock";
        if (environment is not ("mock" or "staging"))
            return Problems.Forbidden(ctx, "policy_denied", "Evaluation is disabled in this environment");
        if (body is null || body.Tool is null) return Problems.Validation(ctx, "tool", "tool is required");
        return Results.Ok(new PolicyService().Evaluate(body, caller));
    }
}
