using Jarvis.Providers;

namespace Jarvis.Api.Services;

/// <summary>
/// A transcriber for tests and fixtures (selected with Jarvis:Transcriber=stub in the mock environment only): it "hears" the first bytes
/// of the recording as text, so a test can send text bytes and get them back, including filler that the filter must drop.
/// </summary>
public sealed class StubTranscriber : ITranscriber
{
    public string Name => "stub";

    public Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken ct) =>
        Task.FromResult(System.Text.Encoding.UTF8.GetString(audio, 0, Math.Min(audio.Length, 500)));
}
