using Jarvis.Providers;
using Jarvis.Providers.Live;

namespace Jarvis.Api.Services;

/// <summary>
/// Picks the text-to-speech voice. Only two providers exist: Groq (default, same GROQ_API_KEY as the chat models) and ElevenLabs
/// (optional premium voice, ELEVENLABS_API_KEY). Jarvis:TtsProvider is groq, elevenlabs or auto (Groq if its key is set, otherwise ElevenLabs).
/// With no usable key there is no server voice and the browser speaks instead. Keys are read when a request is made and never stored.
/// </summary>
public sealed class SpeakerSelector(IConfiguration config, HttpClient http)
{
    public ISpeaker? Resolve()
    {
        // Tests and fixtures only: the stub voices exist in the mock environment and nowhere else.
        if ((config["Jarvis:Environment"] ?? "mock") == "mock" && config["Jarvis:Speaker"] is "stub" or "stub-fail")
            return new StubSpeaker(fail: config["Jarvis:Speaker"] == "stub-fail");

        var hasGroq = !string.IsNullOrWhiteSpace(config["GROQ_API_KEY"]);
        var hasEleven = !string.IsNullOrWhiteSpace(config["ELEVENLABS_API_KEY"]);
        return (config["Jarvis:TtsProvider"] ?? "off") switch // off by default: server voices are paid per character, so they run only when the owner sets Jarvis:TtsProvider (groq, elevenlabs or auto); the free browser voice speaks otherwise
        {
            "groq" when hasGroq => Groq(),
            "elevenlabs" when hasEleven => Eleven(),
            "auto" when hasGroq => Groq(),
            "auto" when hasEleven => Eleven(),
            _ => null,
        };
    }

    private ISpeaker Groq() => new GroqSpeaker(http, () => config["GROQ_API_KEY"], voice: config["Jarvis:GroqTtsVoice"],
        catalog: _speechCatalog ??= Jarvis.Providers.Live.ModelCatalog.ForGroqSpeech(http, () => config["GROQ_API_KEY"], config["Jarvis:GroqTtsModel"]));
    private Jarvis.Providers.Live.ModelCatalog? _speechCatalog;

    private ISpeaker Eleven() => new ElevenLabsSpeaker(http, () => config["ELEVENLABS_API_KEY"], config["Jarvis:ElevenLabsVoiceId"] ?? "21m00Tcm4TlvDq8ikWAM");
}

/// <summary>A voice for tests (Jarvis:Speaker=stub, or stub-fail to simulate a provider outage). Mock environment only.</summary>
public sealed class StubSpeaker(bool fail) : ISpeaker
{
    public string Name => "stub";

    public Task<SpeechAudio> SynthesizeAsync(string text, CancellationToken ct) =>
        fail ? throw new ProviderException(ErrorCodes.ProviderUnavailable, "cannot reach groq", failover: false)
             : Task.FromResult(new SpeechAudio(System.Text.Encoding.ASCII.GetBytes("RIFFstub:" + text), "audio/wav"));
}
