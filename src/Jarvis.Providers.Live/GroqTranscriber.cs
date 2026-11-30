using System.Text.Json;

namespace Jarvis.Providers.Live;

/// <summary>
/// Groq's Whisper endpoint (OpenAI-compatible). Same rules as the chat providers: the HttpClient is injected, the key comes from a function
/// and goes only into the Authorization header, and failures become provider errors whose messages never contain the key, the URL or the body.
/// </summary>
public sealed class GroqTranscriber(HttpClient http, Func<string?> apiKey, string model = "whisper-large-v3-turbo", string baseUrl = "https://api.groq.com/openai/v1") : ITranscriber
{
    public string Name => "groq-whisper";
    public override string ToString() => "groq-whisper"; // never prints configuration

    public async Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new ProviderException(HttpFailures.AuthFailed, "groq has no API key", failover: false);

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(audio);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(SafeType(contentType));
        form.Add(file, "file", "audio" + Extension(contentType));
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("json"), "response_format");
        form.Add(new StringContent("0"), "temperature");

        using var msg = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/audio/transcriptions") { Content = form };
        msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);

        HttpResponseMessage res;
        try { res = await http.SendAsync(msg, ct); }
        catch (HttpRequestException) { throw HttpFailures.Network("groq"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw HttpFailures.Network("groq"); } // the HTTP client's own timeout
        using (res)
        {
            if (HttpFailures.FromStatus("groq", res.StatusCode) is { } err) throw err;
            try
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                return doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim() : "";
            }
            catch (JsonException) { throw new ProviderException(ErrorCodes.InvalidJson, "groq sent invalid JSON", failover: false); }
            catch (IOException) { throw HttpFailures.Network("groq"); } // the connection dropped while the reply was being read
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw HttpFailures.Network("groq"); }
        }
    }

    // Only a plain audio/* type is forwarded; anything else is sent as generic audio so a hostile header cannot shape the request.
    // Parameters such as ;codecs=opus (what browsers send) are dropped: only the base type is forwarded.
    private static string SafeType(string contentType)
    {
        var baseType = contentType.Split(';')[0].Trim();
        return baseType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) && baseType.Length < 30 && baseType.All(c => char.IsLetterOrDigit(c) || c is '/' or '-' or '.' or '+')
            ? baseType : "audio/webm";
    }

    private static string Extension(string contentType) => contentType.ToLowerInvariant() switch
    {
        var t when t.StartsWith("audio/ogg") => ".ogg",
        var t when t.StartsWith("audio/wav") || t.StartsWith("audio/x-wav") => ".wav",
        var t when t.StartsWith("audio/mp4") => ".m4a",
        var t when t.StartsWith("audio/mpeg") => ".mp3",
        _ => ".webm",
    };
}
