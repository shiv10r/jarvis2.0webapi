using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // /health is the hosting probe; /api/v1/health is the contract route.
        app.MapGet("/health", Handle);
        app.MapGet("/api/v1/health", Handle);
    }

    private static IResult Handle(IConfiguration config)
    {
        var env = config["Jarvis:Environment"] ?? "mock";
        return Results.Ok(new HealthResponse("ok", "0.1.0", env, DateTimeOffset.UtcNow));
    }
}
