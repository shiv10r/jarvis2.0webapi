using Jarvis.Api.Endpoints;
using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Endpoints;

public static class MeEndpoints
{
    public static void MapMeEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/me", Handle);

    private static IResult Handle(HttpContext ctx, IConfiguration config)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        return Results.Ok(new MeResponse(
            new UserInfo(caller.UserId, caller.DisplayName, caller.Roles),
            new DeviceInfo(caller.DeviceId, caller.DeviceKind, caller.Trusted),
            caller.AllowedModes));
    }
}
