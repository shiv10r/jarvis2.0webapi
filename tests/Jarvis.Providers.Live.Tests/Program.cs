using System.Net;
using System.Text;
using System.Text.Json;
using Jarvis.Providers;
using Jarvis.Providers.Live;

// Plain console tests (xunit is not approved). Every test uses a fake HTTP handler: no network, no real key.
const string Key = "SECRET-KEY-VALUE-123";
var failed = 0;
async Task T(string name, Func<Task> body)
{
    try { await body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.Message}"); }
}
void True(bool v, string what) { if (!v) throw new Exception(what); }

static async Task<List<ProviderChunk>> Drain(ILlmProvider p, ProviderRequest r) { var l = new List<ProviderChunk>(); await foreach (var c in p.StreamAsync(r, default)) l.Add(c); return l; }
static ProviderRequest Req(params ChatMessage[] m) => new("test@1", m.Length == 0 ? [new("user", "hi")] : m);
static HttpClient Client(Fake f) => new(f);

var groqText = "data: {\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"lo\"}}]}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":3}}\n\ndata: [DONE]\n\n";
var groqTool = "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"fs.read\",\"arguments\":\"{\\\"pa\"}}]}}]}\n\ndata: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"th\\\":\\\"a.txt\\\"}\"}}]}}]}\n\ndata: [DONE]\n\n";
var gemText = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hi \"}]}}]}\n\ndata: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"there\"}]}}],\"usageMetadata\":{\"promptTokenCount\":9,\"candidatesTokenCount\":2}}\n\n";
var gemTool = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"fs.list\",\"args\":{\"path\":\".\"}}}]}}]}\n\n";

await T("temperature is sent only when it is set, within range", async () =>
{
    foreach (var (value, groqWant, gemWant) in new (double?, string?, string?)[] { (0.2, "\"temperature\":0.2", "\"generationConfig\":{\"temperature\":0.2}"), (9, "\"temperature\":2", "\"generationConfig\":{\"temperature\":2}"), (null, null, null) })
    {
        var request = Req() with { Temperature = value };
        var groq = new Fake(HttpStatusCode.OK, groqText);
        await Drain(new GroqProvider(Client(groq), () => Key), request);
        var gem = new Fake(HttpStatusCode.OK, gemText);
        await Drain(new GeminiProvider(Client(gem), () => Key), request);
        True(groqWant is null ? !groq.LastBody!.Contains("temperature") : groq.LastBody!.Contains(groqWant), "groq " + value);
        True(gemWant is null ? !gem.LastBody!.Contains("temperature") : gem.LastBody!.Contains(gemWant), "gemini " + value);
    }
});

await T("groq: streams text deltas and reports usage", async () =>
{
    var f = new Fake(HttpStatusCode.OK, groqText);
    var chunks = await Drain(new GroqProvider(Client(f), () => Key), Req());
    True(string.Concat(chunks.Where(c => c.Kind == ChunkKind.TextDelta).Select(c => c.Text)) == "Hello", "text");
    var u = chunks.Last().Usage!;
    True(chunks.Last().Kind == ChunkKind.Done && u.InputTokens == 12 && u.OutputTokens == 3 && u.Provider == "groq", "usage");
});
await T("groq: key only in the Authorization header, never in the URL or body", async () =>
{
    var f = new Fake(HttpStatusCode.OK, groqText);
    await Drain(new GroqProvider(Client(f), () => Key), Req());
    True(f.Last!.Headers.GetValues("Authorization").Single() == "Bearer " + Key, "header");
    True(!f.Last.RequestUri!.ToString().Contains(Key) && !f.LastBody!.Contains(Key), "key in url or body");
    True(f.Last.RequestUri!.Host == "api.groq.com", "host");
});
await T("groq: sends the tools and rebuilds streamed tool-call arguments", async () =>
{
    var f = new Fake(HttpStatusCode.OK, groqTool);
    var tools = new[] { new ToolSpec("fs.read", "read", "{\"type\":\"object\"}") };
    var chunks = await Drain(new GroqProvider(Client(f), () => Key), new ProviderRequest("t", [new("user", "x")], tools));
    var call = chunks.Single(c => c.Kind == ChunkKind.ToolCalls).ToolCalls!.Single();
    True(call.Name == "fs.read" && call.Args.GetProperty("path").GetString() == "a.txt", "args " + call.Args);
    True(f.LastBody!.Contains("\"tools\"") && f.LastBody.Contains("fs.read"), "tools sent");
});
await T("groq: tool results are sent as user text", async () =>
{
    var f = new Fake(HttpStatusCode.OK, groqText);
    await Drain(new GroqProvider(Client(f), () => Key), Req(new("user", "go"), new("tool", "<tool_output>X</tool_output>")));
    using var d = JsonDocument.Parse(f.LastBody!);
    True(d.RootElement.GetProperty("messages")[1].GetProperty("role").GetString() == "user", "role mapped");
});
await T("gemini: streams text and usage; key in x-goog-api-key only", async () =>
{
    var f = new Fake(HttpStatusCode.OK, gemText);
    var chunks = await Drain(new GeminiProvider(Client(f), () => Key), Req(new("system", "be brief"), new("user", "hi")));
    True(string.Concat(chunks.Where(c => c.Kind == ChunkKind.TextDelta).Select(c => c.Text)) == "Hi there", "text");
    True(chunks.Last().Usage!.InputTokens == 9, "usage");
    True(f.Last!.Headers.GetValues("x-goog-api-key").Single() == Key, "header");
    True(!f.Last.RequestUri!.ToString().Contains(Key), "key in url");
    True(f.LastBody!.Contains("systemInstruction") && f.LastBody.Contains("be brief"), "system instruction");
});
await T("gemini: function calls become tool calls", async () =>
{
    var chunks = await Drain(new GeminiProvider(Client(new Fake(HttpStatusCode.OK, gemTool)), () => Key), Req());
    var call = chunks.Single(c => c.Kind == ChunkKind.ToolCalls).ToolCalls!.Single();
    True(call.Name == "fs.list" && call.Args.GetProperty("path").GetString() == ".", "call");
});
await T("http errors map to router errors and never contain the key or the body", async () =>
{
    foreach (var (code, want) in new[] { (HttpStatusCode.Unauthorized, "auth_failed"), (HttpStatusCode.TooManyRequests, "rate_limited"), (HttpStatusCode.InternalServerError, "provider_unavailable"), (HttpStatusCode.BadRequest, "provider_unavailable") })
        foreach (ILlmProvider p in new ILlmProvider[] { new GroqProvider(Client(new Fake(code, "echo " + Key)), () => Key), new GeminiProvider(Client(new Fake(code, "echo " + Key)), () => Key) })
        {
            try { await Drain(p, Req()); throw new Exception("no error for " + code); }
            catch (ProviderException e) { True(e.Code == want && e.Failover && !e.Message.Contains(Key) && !e.Message.Contains("echo"), $"{p.Name} {code}: {e.Code} / {e.Message}"); }
        }
});
await T("a network failure is a provider_unavailable without the inner message", async () =>
{
    try { await Drain(new GroqProvider(Client(Fake.Throwing(Key)), () => Key), Req()); throw new Exception("no error"); }
    catch (ProviderException e) { True(e.Code == "provider_unavailable" && !e.Message.Contains(Key), e.Message); }
});
await T("a missing key fails over without any request", async () =>
{
    var f = new Fake(HttpStatusCode.OK, groqText);
    try { await Drain(new GroqProvider(Client(f), () => null), Req()); throw new Exception("no error"); }
    catch (ProviderException e) { True(e.Code == "auth_failed" && f.Last is null, "request sent without a key"); }
});
await T("invalid JSON in the stream is invalid_json and does not fail over", async () =>
{
    try { await Drain(new GroqProvider(Client(new Fake(HttpStatusCode.OK, "data: {not json\n\n")), () => Key), Req()); throw new Exception("no error"); }
    catch (ProviderException e) { True(e.Code == "invalid_json" && !e.Failover, e.Code); }
});
await T("providers never print the key", async () =>
{
    True(!new GroqProvider(Client(new Fake(HttpStatusCode.OK, "")), () => Key).ToString().Contains(Key), "groq");
    True(!new GeminiProvider(Client(new Fake(HttpStatusCode.OK, "")), () => Key).ToString().Contains(Key), "gemini");
    await Task.CompletedTask;
});
await T("registry: no keys means the fallback only and no live provider", async () =>
{
    var fallback = new Fixed("fallback");
    var p = ProviderRegistry.Build(_ => null, new HttpClient(Fake.Throwing("no network allowed")), fallback);
    True(ReferenceEquals(p, fallback), "fallback expected");
    True(ProviderRegistry.Configured(_ => null).Count == 0, "configured");
    var chunks = await Drain(p, Req());
    True(chunks[0].Text == "fallback", "fallback answers");
});
await T("registry: keys give groq, gemini, then the fallback, and failover reaches the fallback", async () =>
{
    var env = new Dictionary<string, string?> { ["GROQ_API_KEY"] = Key, ["GEMINI_API_KEY"] = Key };
    True(ProviderRegistry.Configured(n => env.GetValueOrDefault(n)).SequenceEqual(["groq", "gemini"]), "configured order");
    var p = ProviderRegistry.Build(n => env.GetValueOrDefault(n), new HttpClient(new Fake(HttpStatusCode.InternalServerError, "x")), new Fixed("fallback"));
    var chunks = await Drain(p, Req());
    True(chunks.Any(c => c.Text == "fallback"), "both live providers failed, the fallback must answer");
});
await T("registry: values are read through the function and never stored in a visible field", async () =>
{
    var reads = 0;
    var p = ProviderRegistry.Build(n => { reads++; return n == "GROQ_API_KEY" ? Key : null; }, new HttpClient(new Fake(HttpStatusCode.OK, groqText)), new Fixed("fb"));
    True(!p.ToString()!.Contains(Key) && !p.Name.Contains(Key), "key printed");
    await Task.CompletedTask;
});

failed += await Jarvis.Providers.Live.Tests.TranscriberTests.Run();
failed += await Jarvis.Providers.Live.Tests.SpeakerTests.Run();

await T("model picker: Groq skips speech and guard models and prefers a current chat model", async () =>
{
    True(ModelPicker.GroqChat(["whisper-large-v3", "playai-tts", "llama-guard-4-12b", "openai/gpt-oss-20b", "llama-3.3-70b-versatile"]) == "openai/gpt-oss-20b", "gpt-oss before llama");
    True(ModelPicker.GroqChat(["whisper-large-v3", "openai/gpt-oss-120b", "openai/gpt-oss-20b"]) == "openai/gpt-oss-120b", "120b first");
    True(ModelPicker.GroqChat(["whisper-large-v3", "canopylabs/orpheus-v1-english", "meta-llama/llama-4-scout-17b-16e-instruct"]) == "meta-llama/llama-4-scout-17b-16e-instruct", "never a speech model");
    True(ModelPicker.GroqChat(["whisper-large-v3", "playai-tts"]) is null, "nothing usable gives null");
    True(ModelPicker.GroqChat([]) is null, "empty list gives null");
    True(ModelPicker.GroqSpeech(["whisper-large-v3", "canopylabs/orpheus-v1-english", "playai-tts"]) == "canopylabs/orpheus-v1-english", "orpheus preferred for speech");
    await Task.CompletedTask;
});
await T("model picker: Gemini takes the newest stable flash model and avoids lite, image, tts and preview", async () =>
{
    True(ModelPicker.GeminiChat(["gemini-2.5-flash", "gemini-3.5-flash", "gemini-3.7-flash-preview", "gemini-3.5-flash-lite", "gemini-3.6-flash-image", "gemini-3.5-flash-tts", "gemma-3-27b"]) == "gemini-3.5-flash", "newest stable flash");
    True(ModelPicker.GeminiChat(["gemini-2.5-flash-lite", "gemini-3.7-flash-preview"]) == "gemini-3.7-flash-preview", "preview only if no stable");
    True(ModelPicker.GeminiChat(["gemini-3.1-flash-lite"]) == "gemini-3.1-flash-lite", "lite as the last resort");
    True(ModelPicker.GeminiChat([]) is null, "empty list gives null");
    await Task.CompletedTask;
});
await T("a catalog asks the live model list; a pinned name skips the lookup; a failing list gives null", async () =>
{
    var list = new Fake(HttpStatusCode.OK, "{\"data\":[{\"id\":\"whisper-large-v3\"},{\"id\":\"openai/gpt-oss-120b\"}]}");
    var catalog = ModelCatalog.ForGroq(new HttpClient(list), () => Key, null);
    True(await catalog.GetAsync(default) == "openai/gpt-oss-120b", "picked from the list");
    True(list.Last!.RequestUri!.AbsolutePath.EndsWith("/models"), "asked the models endpoint");
    var pinned = ModelCatalog.ForGroq(new HttpClient(new Fake(HttpStatusCode.InternalServerError, "x")), () => Key, "my-pinned-model");
    True(await pinned.GetAsync(default) == "my-pinned-model", "pinned wins, no call needed");
    var broken = ModelCatalog.ForGroq(new HttpClient(new Fake(HttpStatusCode.InternalServerError, "x")), () => Key, null);
    True(await broken.GetAsync(default) is null, "a failing list call gives null so the built-in name is tried");
});
await T("the provider sends the discovered model in its request", async () =>
{
    var chat = new Fake(HttpStatusCode.OK, groqText);
    var http = new HttpClient(new ByPath(new Fake(HttpStatusCode.OK, "{\"data\":[{\"id\":\"openai/gpt-oss-120b\"}]}"), chat));
    await Drain(new GroqProvider(http, () => Key, catalog: ModelCatalog.ForGroq(http, () => Key, null)), Req());
    True(chat.LastBody!.Contains("\"model\":\"openai/gpt-oss-120b\""), "request used the discovered model: " + chat.LastBody);
});

Console.WriteLine($"\n{(failed == 0 ? "all passed" : failed + " failed")}");
return failed == 0 ? 0 : 1;

sealed class Fixed(string text) : ILlmProvider
{
    public string Name => "fixed";
    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        yield return new ProviderChunk(ChunkKind.TextDelta, Text: text);
        yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord("fixed", "fixed", r.PromptId, 0, 0, 0m, 0, 0, false));
    }
}

/// <summary>A fake HTTP handler: records the last request and returns a canned status and body (or throws).</summary>
sealed class Fake(HttpStatusCode status, string body, string? throwMessage = null) : HttpMessageHandler
{
    public HttpRequestMessage? Last { get; private set; }
    public string? LastBody { get; private set; }
    public static Fake Throwing(string message) => new(HttpStatusCode.OK, "", message);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Last = request;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        if (throwMessage is not null) throw new HttpRequestException(throwMessage);
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };
    }
}

/// <summary>Sends calls to the models list to one fake and everything else to another.</summary>
sealed class ByPath(HttpMessageHandler models, HttpMessageHandler chat) : HttpMessageHandler
{
    private readonly HttpMessageInvoker _models = new(models), _chat = new(chat);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        (request.RequestUri!.AbsolutePath.EndsWith("/models") ? _models : _chat).SendAsync(request, ct);
}
