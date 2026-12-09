using System.Text.Json;
using Jarvis.Api.Services;
using Jarvis.Providers;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// POST /api/v1/voice/speak: one sentence of text in, audio out (Groq or ElevenLabs voice). Owner token only (each call costs a request),
/// at most 1,000 characters, rate limited per minute and by a daily character budget, nothing stored. With no voice key the answer is 503 and the web app speaks with the browser voice.
/// </summary>
public static class SpeakEndpoints
{
    public const int MaxChars = 1000;
    private const int MaxBodyBytes = 8 * 1024;

    public static void MapSpeakEndpoints(this IEndpointRouteBuilder app) => app.MapPost("/api/v1/voice/speak", Speak);

    private static async Task<IResult> Speak(HttpContext ctx, IConfiguration config, SpeakerSelector speakers, RateGate gate, CancellationToken ct)
    {
        var caller = Caller.From(ctx, config);
        if (caller is null) return Problems.Unauthenticated(ctx);
        if (caller.IsDemo) return Problems.Forbidden(ctx, "mode_not_allowed", "Voice needs the owner token");
        if (ctx.Request.ContentLength > MaxBodyBytes) return Problems.Make(ctx, 413, "text_too_long", "Text too long");

        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("speak:" + caller.UserId, config.GetValue("Jarvis:SpeakCallsPerMinute", 30), TimeSpan.FromMinutes(1), out var wait))
            return Problems.RateLimited(ctx, wait);

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int n;
        while ((n = await ctx.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBodyBytes) return Problems.Make(ctx, 413, "text_too_long", "Text too long");
        }

        string? text;
        try
        {
            using var doc = JsonDocument.Parse(buffer.ToArray());
            text = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch (JsonException) { text = null; }
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return Problems.Make(ctx, 400, "validation_failed", "Send {\"text\": \"...\"}");
        if (text.Length > MaxChars) return Problems.Make(ctx, 413, "text_too_long", "Text too long", $"At most {MaxChars} characters per request.");

        // A daily character budget: the per-minute limit alone would still allow millions of billed characters a day.
        if ((config["Jarvis:Environment"] ?? "mock") != "mock" && !gate.TryTake("speakchars:" + caller.UserId, config.GetValue("Jarvis:SpeakCharsPerDay", 20000), TimeSpan.FromHours(24), out var budgetWait, text.Length))
            return Problems.RateLimited(ctx, budgetWait);

        var speaker = speakers.Resolve();
        if (speaker is null)
            return Problems.Make(ctx, 503, "tts_unavailable", "No server voice is set up", "Set GROQ_API_KEY (or ELEVENLABS_API_KEY). The app uses the browser's own voice meanwhile.");

        try
        {
            var audio = await speaker.SynthesizeAsync(text, ct);
            return Results.File(audio.Bytes, audio.ContentType);
        }
        catch (ProviderException ex)
        {
            // Our own short reason goes to the server log only (it names the provider and the HTTP status, never a key or a body).
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Jarvis.Speak").LogWarning("voice failed: {Provider} {Code}: {Reason}", speaker.Name, ex.Code, ex.Message);
            // The provider's own message is never passed on: it could describe the request.
            return Problems.Make(ctx, 502, "tts_failed", "The voice service failed", "The speech service could not speak this. The app uses the browser voice instead.");
        }
    }
}
