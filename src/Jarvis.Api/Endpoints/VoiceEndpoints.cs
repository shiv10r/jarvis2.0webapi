using Jarvis.AgentLoop.Helpers;
using Jarvis.Api.Services;
using Jarvis.Providers;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// POST /api/v1/voice/transcribe: one short recording in, text out (speech to text through Groq Whisper). It is the server-side path for
/// browsers without built-in speech recognition. The owner token is required (each call costs a model request), recordings are capped
/// at 2 MB and are never stored, and known silence-hallucinations ("thanks for watching") are filtered out of the result.
/// </summary>
public static class VoiceEndpoints
{
    public const int MaxAudioBytes = 2 * 1024 * 1024;

    public static void MapVoiceEndpoints(this IEndpointRouteBuilder app) => app.MapPost("/api/v1/voice/transcribe", Transcribe);

    private static async Task<IResult> Transcribe(HttpContext ctx, IConfiguration config, ITranscriber transcriber, RateGate gate, CancellationToken ct)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "Voice needs the owner token");

        var type = ctx.Request.ContentType ?? "";
        if (!type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            return Problems.Make(ctx, 415, "unsupported_media", "Send audio", "The body must be a recording with an audio/* content type.");
        if (ctx.Request.ContentLength > MaxAudioBytes)
            return Problems.Make(ctx, 413, "audio_too_large", "Recording too long", $"Recordings are limited to {MaxAudioBytes / 1024 / 1024} MB.");

        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("voice:" + caller.UserId, config.GetValue("Jarvis:VoiceCallsPerMinute", 30), TimeSpan.FromMinutes(1), out var wait))
            return Problems.RateLimited(ctx, wait);
        if (transcriber is not StubTranscriber && string.IsNullOrWhiteSpace(config["GROQ_API_KEY"]))
            return Problems.Make(ctx, 503, "transcription_unavailable", "Speech to text is not set up", "No GROQ_API_KEY is configured. The app can use the browser's own speech recognition instead.");

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int n;
        while ((n = await ctx.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxAudioBytes) return Problems.Make(ctx, 413, "audio_too_large", "Recording too long");
        }
        if (buffer.Length == 0) return Problems.Make(ctx, 400, "validation_failed", "Empty recording");

        try
        {
            var text = TranscriptFilter.Clean(await transcriber.TranscribeAsync(buffer.ToArray(), type, ct));
            return Results.Ok(new { text });
        }
        catch (ProviderException)
        {
            // The provider's own message is never passed on: it could describe the request.
            return Problems.Make(ctx, 502, "transcription_failed", "Speech to text failed", "The speech service could not transcribe this recording. Try again.");
        }
    }
}
