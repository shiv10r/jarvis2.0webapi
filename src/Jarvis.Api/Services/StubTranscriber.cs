using Jarvis.Providers;

namespace Jarvis.Api.Services;

/// <summary>
/// A transcriber for tests and fixtures (Jarvis:Transcriber=stub, or stub-fail; the mock environment only). "stub" "hears" the first bytes of the
/// recording as text, so a test can send text bytes and get them back, including filler that the filter must drop. "stub-fail" always fails
/// like a provider timeout, so the endpoint's 502 path can be tested over real HTTP.
/// </summary>
public sealed class StubTranscriber(bool fail = false) : ITranscriber
{
    public string Name => "stub";

    public Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken ct) =>
        fail
            ? throw new ProviderException(ErrorCodes.ProviderUnavailable, "cannot reach groq", failover: false)
            : Task.FromResult(System.Text.Encoding.UTF8.GetString(audio, 0, Math.Min(audio.Length, 500)));
}
