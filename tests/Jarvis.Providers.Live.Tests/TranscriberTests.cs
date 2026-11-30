using System.Net;
using System.Text;
using Jarvis.Providers;
using Jarvis.Providers.Live;

namespace Jarvis.Providers.Live.Tests;

/// <summary>Groq Whisper client against a fake HTTP handler: no network, no real key. Returns the number of failures.</summary>
internal static class TranscriberTests
{
    private const string Key = "SECRET-KEY-VALUE-123";

    private sealed class Handler(HttpStatusCode status, string body, string? throwMessage = null, bool timeout = false, bool resetWhileReading = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string LastBody { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            LastBody = request.Content is null ? "" : Encoding.Latin1.GetString(await request.Content.ReadAsByteArrayAsync(ct));
            if (throwMessage is not null) throw new HttpRequestException(throwMessage);
            if (timeout) throw new TaskCanceledException("the HTTP client's timeout"); // not caused by the caller's token
            if (resetWhileReading) return new HttpResponseMessage(status) { Content = new ThrowingContent() };
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class ThrowingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => throw new IOException("reset");
        protected override bool TryComputeLength(out long length) { length = -1; return false; }
        protected override Task<Stream> CreateContentReadStreamAsync() => throw new IOException("connection reset");
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS transcriber: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL transcriber: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        async Task<ProviderException> Fails(Handler h, Func<string?>? key = null)
        {
            try { await new GroqTranscriber(new HttpClient(h), key ?? (() => Key)).TranscribeAsync([1, 2, 3], "audio/webm", default); }
            catch (ProviderException e) { return e; }
            throw new Exception("no error was raised");
        }

        await T("returns the transcribed text, trimmed", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, "{\"text\":\"  list the files \"}");
            var text = await new GroqTranscriber(new HttpClient(h), () => Key).TranscribeAsync([1, 2, 3, 4], "audio/webm;codecs=opus", default);
            True(text == "list the files", "text was: " + text);
        });

        await T("sends the audio and model as a multipart form to the Groq transcription endpoint", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, "{\"text\":\"x\"}");
            await new GroqTranscriber(new HttpClient(h), () => Key).TranscribeAsync([9, 9, 9], "audio/ogg", default);
            True(h.Last!.RequestUri!.Host == "api.groq.com" && h.Last.RequestUri.AbsolutePath.EndsWith("/audio/transcriptions"), "wrong endpoint " + h.Last.RequestUri);
            True(h.LastBody.Contains("whisper-large-v3-turbo") && h.LastBody.Contains("name=file") && h.LastBody.Contains("audio.ogg"), "form fields missing");
        });

        await T("the key is only in the Authorization header, never in the URL or body", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, "{\"text\":\"x\"}");
            await new GroqTranscriber(new HttpClient(h), () => Key).TranscribeAsync([1], "audio/webm", default);
            True(h.Last!.Headers.GetValues("Authorization").Single() == "Bearer " + Key, "header");
            True(!h.Last.RequestUri!.ToString().Contains(Key) && !h.LastBody.Contains(Key), "key leaked");
        });

        await T("a hostile content type is replaced, not forwarded", async () =>
        {
            var h = new Handler(HttpStatusCode.OK, "{\"text\":\"x\"}");
            await new GroqTranscriber(new HttpClient(h), () => Key).TranscribeAsync([1], "text/html\r\nX-Evil: 1", default);
            True(!h.LastBody.Contains("X-Evil") && h.LastBody.Contains("audio/webm"), "content type was forwarded");
        });

        await T("no key, a rejected key, a rate limit and an outage become provider errors that never echo the key or body", async () =>
        {
            var none = await Fails(new Handler(HttpStatusCode.OK, "{}"), () => null);
            True(none.Code == "auth_failed", "no key: " + none.Code);
            var bad = await Fails(new Handler(HttpStatusCode.Unauthorized, "{\"error\":\"" + Key + "\"}"));
            True(bad.Code == "auth_failed" && !bad.Message.Contains(Key), "401 mapping");
            True((await Fails(new Handler((HttpStatusCode)429, "{}"))).Code == "rate_limited", "429 mapping");
            True((await Fails(new Handler(HttpStatusCode.BadGateway, "{}"))).Code == ErrorCodes.ProviderUnavailable, "502 mapping");
            var net = await Fails(new Handler(HttpStatusCode.OK, "", "dial api.groq.com?key=" + Key));
            True(!net.Message.Contains(Key) && !net.Message.Contains("api.groq.com"), "network error echoed details: " + net.Message);
        });

        await T("an invalid reply becomes an error, and a reply without text is empty", async () =>
        {
            True((await Fails(new Handler(HttpStatusCode.OK, "not json"))).Code == ErrorCodes.InvalidJson, "invalid json");
            True(await new GroqTranscriber(new HttpClient(new Handler(HttpStatusCode.OK, "{}")), () => Key).TranscribeAsync([1], "audio/webm", default) == "", "missing text");
        });

        await T("a timeout or a connection reset while reading becomes a provider error, so the API answers 502 and not 500", async () =>
        {
            var timeout = await Fails(new Handler(HttpStatusCode.OK, "", timeout: true));
            True(timeout.Code == ErrorCodes.ProviderUnavailable && !timeout.Message.Contains("api.groq.com"), "timeout: " + timeout.Code + " " + timeout.Message);
            var reset = await Fails(new Handler(HttpStatusCode.OK, "", resetWhileReading: true));
            True(reset.Code == ErrorCodes.ProviderUnavailable, "reset: " + reset.Code);
        });

        return failed;
    }
}
