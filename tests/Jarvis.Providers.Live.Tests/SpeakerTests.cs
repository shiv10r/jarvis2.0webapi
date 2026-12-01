using System.Net;
using System.Text;
using Jarvis.Providers;
using Jarvis.Providers.Live;

namespace Jarvis.Providers.Live.Tests;

/// <summary>Groq and ElevenLabs voices against a fake HTTP handler: request shape, key placement, failures. No network, no real key.</summary>
internal static class SpeakerTests
{
    private const string Key = "SECRET-KEY-VALUE-123";

    private sealed class Handler(HttpStatusCode status, byte[] body, string type = "audio/wav", string? throwMessage = null, bool timeout = false, bool big = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string LastBody { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            LastBody = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (throwMessage is not null) throw new HttpRequestException(throwMessage);
            if (timeout) throw new TaskCanceledException("the HTTP client's timeout");
            var bytes = big ? new byte[5 * 1024 * 1024 + 10] : body;
            var res = new HttpResponseMessage(status) { Content = new ByteArrayContent(bytes) };
            res.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return res;
        }
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS speaker: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL speaker: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        var wav = Encoding.ASCII.GetBytes("RIFFdata");
        async Task<ProviderException> Fails(ISpeaker s)
        {
            try { await s.SynthesizeAsync("hello", default); }
            catch (ProviderException e) { return e; }
            throw new Exception("no error was raised");
        }

        await T("groq: posts the text, model and voice as JSON and returns the audio", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, wav);
            var a = await new GroqSpeaker(new HttpClient(h), () => Key).SynthesizeAsync("Hello there.", default);
            True(a.Bytes.SequenceEqual(wav) && a.ContentType == "audio/wav", "audio or type wrong: " + a.ContentType);
            True(h.Last!.RequestUri!.Host == "api.groq.com" && h.Last.RequestUri.AbsolutePath.EndsWith("/audio/speech"), "endpoint " + h.Last.RequestUri);
            True(h.LastBody.Contains("\"input\":\"Hello there.\"") && h.LastBody.Contains("orpheus") && h.LastBody.Contains("\"voice\":\"troy\"") && h.LastBody.Contains("wav"), "body: " + h.LastBody);
        });

        await T("elevenlabs: posts to the voice's URL with the key in xi-api-key and returns mp3", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, [1, 2, 3], "audio/mpeg");
            var a = await new ElevenLabsSpeaker(new HttpClient(h), () => Key).SynthesizeAsync("Hello there.", default);
            True(a.ContentType == "audio/mpeg" && a.Bytes.Length == 3, "result wrong");
            True(h.Last!.RequestUri!.Host == "api.elevenlabs.io" && h.Last.RequestUri.AbsolutePath.Contains("/text-to-speech/21m00Tcm4TlvDq8ikWAM"), "url " + h.Last.RequestUri);
            True(h.Last.Headers.GetValues("xi-api-key").Single() == Key && h.LastBody.Contains("\"text\":\"Hello there.\""), "header or body wrong");
        });

        await T("the key is only in the auth header, never in the URL or body, for both voices", async () =>
        {
            var g = new Handler(HttpStatusCode.OK, wav);
            await new GroqSpeaker(new HttpClient(g), () => Key).SynthesizeAsync("x", default);
            True(g.Last!.Headers.GetValues("Authorization").Single() == "Bearer " + Key && !g.Last.RequestUri!.ToString().Contains(Key) && !g.LastBody.Contains(Key), "groq key leaked");
            var e = new Handler(HttpStatusCode.OK, wav, "audio/mpeg");
            await new ElevenLabsSpeaker(new HttpClient(e), () => Key).SynthesizeAsync("x", default);
            True(!e.Last!.RequestUri!.ToString().Contains(Key) && !e.LastBody.Contains(Key), "elevenlabs key leaked");
        });

        await T("no key, a bad key, a rate limit, an outage, a timeout and a network error are provider errors that never echo the key or URL", async () =>
        {
            foreach (var mk in new Func<Handler, ISpeaker>[] { h => new GroqSpeaker(new HttpClient(h), () => Key), h => new ElevenLabsSpeaker(new HttpClient(h), () => Key) })
            {
                True((await Fails(mk(new Handler(HttpStatusCode.Unauthorized, [])))).Code == "auth_failed", "401");
                True((await Fails(mk(new Handler((HttpStatusCode)429, [])))).Code == "rate_limited", "429");
                True((await Fails(mk(new Handler(HttpStatusCode.BadGateway, [])))).Code == ErrorCodes.ProviderUnavailable, "502");
                True((await Fails(mk(new Handler(HttpStatusCode.OK, [], timeout: true)))).Code == ErrorCodes.ProviderUnavailable, "timeout");
                var net = await Fails(mk(new Handler(HttpStatusCode.OK, [], throwMessage: "dial api.groq.com?key=" + Key)));
                True(!net.Message.Contains(Key) && !net.Message.Contains("dial"), "network error echoed details: " + net.Message);
            }
            True((await Fails(new GroqSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, wav)), () => null))).Code == "auth_failed", "no key (groq)");
            True((await Fails(new ElevenLabsSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, wav)), () => " "))).Code == "auth_failed", "no key (elevenlabs)");
        });

        await T("an empty reply and an oversized reply are errors, not audio", async () =>
        {
            True((await Fails(new GroqSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, [])), () => Key))).Code == ErrorCodes.ProviderUnavailable, "empty");
            True((await Fails(new GroqSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, [], big: true)), () => Key))).Message.Contains("too much"), "oversized");
        });

        await T("a hostile ElevenLabs voice id can never shape the URL", async () =>
        {
            foreach (var bad in new[] { "../../admin", "abc def ghi jkl", "id?x=1", "a" })
                True((await Fails(new ElevenLabsSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, wav)), () => Key, bad))).Code == ErrorCodes.ProviderUnavailable, "accepted voice id: " + bad);
        });

        await T("a reply that is not audio is still handed on as audio of the default type (the type is never taken from the server unless it is audio/*)", async () =>
        {
            var a = await new GroqSpeaker(new HttpClient(new Handler(HttpStatusCode.OK, wav, "text/html")), () => Key).SynthesizeAsync("x", default);
            True(a.ContentType == "audio/wav", "type was " + a.ContentType);
        });

        return failed;
    }
}
