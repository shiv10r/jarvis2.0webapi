using System.Text;
using System.Text.Json;

namespace Jarvis.Providers.Live;

/// <summary>Shared by the speech clients: send one JSON request, read a size-capped audio reply, and turn every failure into a provider error that never echoes the key, the URL or the body.</summary>
internal static class SpeakerHttp
{
    public const int MaxAudioBytes = 5 * 1024 * 1024;

    public static async Task<SpeechAudio> PostAsync(HttpClient http, string provider, HttpRequestMessage msg, string defaultType, CancellationToken ct)
    {
        HttpResponseMessage res;
        try { res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw HttpFailures.Network(provider); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw HttpFailures.Network(provider); } // the client's own timeout
        using (res)
        {
            if (HttpFailures.FromStatus(provider, res.StatusCode) is { } err)
            {
                // The provider's own error text (for example "accept the model terms in the console") is kept in the server log only; it is cut short and is never sent to the client.
                string? reason = null;
                try
                {
                    var raw = await res.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(raw.Length > 4000 ? raw[..4000] : raw);
                    var e = doc.RootElement.TryGetProperty("error", out var eo) ? eo : doc.RootElement;
                    reason = e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                }
                catch { /* no readable reason: the status alone is reported */ }
                throw reason is null ? err : new ProviderException(err.Code, $"{err.Message} Reason: {(reason.Length > 240 ? reason[..240] : reason)}", err.Failover);
            }
            try
            {
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var buffer = new MemoryStream();
                var chunk = new byte[32 * 1024];
                int n;
                while ((n = await stream.ReadAsync(chunk, ct)) > 0)
                {
                    buffer.Write(chunk, 0, n);
                    if (buffer.Length > MaxAudioBytes) throw new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider} sent too much audio", failover: false);
                }
                if (buffer.Length == 0) throw new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider} sent no audio", failover: false);
                var type = res.Content.Headers.ContentType?.MediaType;
                return new SpeechAudio(buffer.ToArray(), type is not null && type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? type : defaultType);
            }
            catch (IOException) { throw HttpFailures.Network(provider); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw HttpFailures.Network(provider); }
        }
    }

    public static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
}

/// <summary>
/// Groq text to speech (OpenAI-compatible /audio/speech). Same key as the chat models (GROQ_API_KEY), so there is nothing extra to set up.
/// The model and voice are settings because Groq changes its voice models; the key goes only into the Authorization header.
/// </summary>
public sealed class GroqSpeaker(HttpClient http, Func<string?> apiKey, string model = "canopylabs/orpheus-v1-english", string? voice = null, string baseUrl = "https://api.groq.com/openai/v1", ModelCatalog? catalog = null) : ISpeaker
{
    public string Name => "groq-tts";
    public override string ToString() => "groq-tts"; // never prints configuration

    public async Task<SpeechAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new ProviderException(HttpFailures.AuthFailed, "groq has no API key", failover: false);
        var useModel = (catalog is null ? null : await catalog.GetAsync(ct)) ?? model; // the live list wins: Groq retires speech models too
        var useVoice = voice ?? (useModel.Contains("orpheus", StringComparison.OrdinalIgnoreCase) ? "troy" : "Fritz-PlayAI");
        using var msg = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/audio/speech") { Content = SpeakerHttp.Json(new { model = useModel, input = text, voice = useVoice, response_format = "wav" }) };
        msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        return await SpeakerHttp.PostAsync(http, "groq", msg, "audio/wav", ct);
    }
}

/// <summary>ElevenLabs text to speech, the optional premium voice. The key goes only into the xi-api-key header; the voice id is validated before it is put in a URL.</summary>
public sealed class ElevenLabsSpeaker(HttpClient http, Func<string?> apiKey, string voiceId = "21m00Tcm4TlvDq8ikWAM", string model = "eleven_flash_v2_5", string baseUrl = "https://api.elevenlabs.io/v1") : ISpeaker
{
    public string Name => "elevenlabs-tts";
    public override string ToString() => "elevenlabs-tts";

    public async Task<SpeechAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new ProviderException(HttpFailures.AuthFailed, "elevenlabs has no API key", failover: false);
        if (voiceId.Length is < 8 or > 40 || !voiceId.All(char.IsLetterOrDigit)) throw new ProviderException(ErrorCodes.ProviderUnavailable, "elevenlabs voice id is invalid", failover: false);
        using var msg = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/text-to-speech/{voiceId}?output_format=mp3_44100_128") { Content = SpeakerHttp.Json(new { text, model_id = model }) };
        msg.Headers.TryAddWithoutValidation("xi-api-key", key);
        return await SpeakerHttp.PostAsync(http, "elevenlabs", msg, "audio/mpeg", ct);
    }
}
