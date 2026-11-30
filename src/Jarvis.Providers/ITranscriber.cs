namespace Jarvis.Providers;

/// <summary>Speech to text. An implementation turns one short recording into text; it never keeps the audio.</summary>
public interface ITranscriber
{
    string Name { get; }

    /// <param name="audio">One short recording (the API caps it before it gets here).</param>
    /// <param name="contentType">For example audio/webm or audio/wav.</param>
    Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken ct);
}
