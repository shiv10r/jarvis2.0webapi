namespace Jarvis.Providers;

/// <summary>One synthesized sentence: the audio bytes and their type (for example audio/wav or audio/mpeg).</summary>
public sealed record SpeechAudio(byte[] Bytes, string ContentType);

/// <summary>Text to speech. An implementation turns a short piece of text into audio; it never keeps the text or the audio.</summary>
public interface ISpeaker
{
    string Name { get; }

    Task<SpeechAudio> SynthesizeAsync(string text, CancellationToken ct);
}
