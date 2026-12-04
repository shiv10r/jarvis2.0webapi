using System.Text.Json;
using Jarvis.Api.Services;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// POST /api/v1/runs/{id}/feedback {rating: "good"|"bad", note?} records whether a run did what the owner wanted. GET /api/v1/feedback lists the latest entries.
/// Owner token only (a demo caller has no run history), the run must be one the caller can see, and each call is rate limited.
/// </summary>
public static class FeedbackEndpoints
{
    private const int MaxBodyBytes = 4 * 1024;

    public static void MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/runs/{id}/feedback", Post);
        app.MapGet("/api/v1/feedback", List);
    }

    private static async Task<IResult> Post(string id, HttpContext ctx, IConfiguration config, RunStore store, FeedbackStore feedback, RateGate gate, CancellationToken ct)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "Feedback needs the owner token");
        if (ctx.Request.ContentLength > MaxBodyBytes) return Problems.Make(ctx, 413, "text_too_long", "Feedback too long");
        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("feedback:" + caller.UserId, 60, TimeSpan.FromMinutes(1), out var wait))
            return Problems.RateLimited(ctx, wait);
        if (!store.CanSee(id, caller.UserId, caller.IsOwner) || store.Get(id) is not { } run) return Problems.Make(ctx, 404, "not_found", "Run not found");

        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        int n;
        while ((n = await ctx.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBodyBytes) return Problems.Make(ctx, 413, "text_too_long", "Feedback too long");
        }
        string? rating = null, note = null;
        try
        {
            using var doc = JsonDocument.Parse(buffer.ToArray());
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                rating = doc.RootElement.TryGetProperty("rating", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                note = doc.RootElement.TryGetProperty("note", out var nt) && nt.ValueKind == JsonValueKind.String ? nt.GetString() : null;
            }
        }
        catch (JsonException) { /* handled below */ }
        if (rating is not ("good" or "bad")) return Problems.Make(ctx, 400, "validation_failed", "rating must be \"good\" or \"bad\"");

        var entry = feedback.Add(id, rating, note, run.Title, run.Status, null); // the reply text is not kept on the run record; title and status are enough to find the run again
        return Results.Json(new { id = entry.Id, entry.RunId, entry.Rating }, statusCode: 202);
    }

    private static IResult List(HttpContext ctx, IConfiguration config, FeedbackStore feedback, int? limit)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo || !caller.IsOwner) return Problems.Forbidden(ctx, "mode_not_allowed", "Feedback is for the owner");
        return Results.Json(new { items = feedback.Recent(limit ?? 25) });
    }
}
