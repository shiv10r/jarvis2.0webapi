using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Jarvis.Providers.Live;

/// <summary>
/// Groq through its OpenAI-compatible chat completions endpoint, streamed. The HttpClient is injected and the key comes from a function,
/// so tests never touch the network. The key goes only into the Authorization header; it is never logged, put in a URL or in a message.
/// </summary>
public sealed class GroqProvider(HttpClient http, Func<string?> apiKey, string model = "llama-3.3-70b-versatile", string baseUrl = "https://api.groq.com/openai/v1", ModelCatalog? catalog = null, int rank = 0) : ILlmProvider
{
    public string Name => rank == 0 ? "groq" : $"groq-{rank + 1}"; // the nth best Groq model, so each has its own circuit breaker
    public override string ToString() => "groq"; // never prints configuration

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new ProviderException(HttpFailures.AuthFailed, "groq has no API key", failover: true);

        var picked = catalog is null ? null : await catalog.GetAsync(ct, rank);
        if (rank > 0 && picked is null) throw new ProviderException(ErrorCodes.ProviderUnavailable, "groq has no further model to try", failover: true);
        var useModel = (rank == 0 ? ModelChoice.For(request.Model, Name) : null) ?? picked ?? model; // the 2nd and 3rd keep their own model, so failover still has somewhere to go // the live list wins over the built-in name, which may be retired
        using var msg = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/chat/completions") { Content = new StringContent(Body(request, useModel), Encoding.UTF8, "application/json") };
        msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);

        var sw = Stopwatch.StartNew();
        HttpResponseMessage res;
        try { res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw HttpFailures.Network(Name); }
        using (res)
        {
            if (HttpFailures.FromStatus(Name, res.StatusCode) is { } err) throw err;
            var calls = new SortedDictionary<int, (string Name, StringBuilder Args)>();
            int inTok = 0, outTok = 0, firstMs = -1;
            await using var body = await res.Content.ReadAsStreamAsync(ct);
            await foreach (var data in SseReader.DataLines(body, ct))
            {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(data); } catch (JsonException) { throw new ProviderException(ErrorCodes.InvalidJson, "groq sent invalid JSON", failover: false); }
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                    { inTok = u.TryGetProperty("prompt_tokens", out var p) ? p.GetInt32() : inTok; outTok = u.TryGetProperty("completion_tokens", out var c) ? c.GetInt32() : outTok; }
                    if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) continue;
                    if (!choices[0].TryGetProperty("delta", out var delta)) continue;
                    if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String && content.GetString() is { Length: > 0 } text)
                    {
                        if (firstMs < 0) firstMs = (int)sw.ElapsedMilliseconds;
                        yield return new ProviderChunk(ChunkKind.TextDelta, Text: text);
                    }
                    if (delta.TryGetProperty("tool_calls", out var tcs))
                        foreach (var tc in tcs.EnumerateArray())
                        {
                            var idx = tc.TryGetProperty("index", out var ix) ? ix.GetInt32() : 0;
                            calls.TryGetValue(idx, out var cur);
                            cur.Args ??= new StringBuilder();
                            if (tc.TryGetProperty("function", out var fn))
                            {
                                if (fn.TryGetProperty("name", out var n) && n.GetString() is { } nm) cur.Name = nm;
                                if (fn.TryGetProperty("arguments", out var a) && a.GetString() is { } frag) cur.Args.Append(frag);
                            }
                            calls[idx] = cur;
                        }
                }
            }
            if (calls.Count > 0)
            {
                var list = new List<ToolCall>();
                foreach (var (name, args) in calls.Values)
                {
                    var raw = args.Length == 0 ? "{}" : args.ToString();
                    JsonElement parsed;
                    try { parsed = JsonDocument.Parse(raw).RootElement.Clone(); } catch (JsonException) { throw new ProviderException(ErrorCodes.InvalidJson, "groq sent invalid tool arguments", failover: false); }
                    list.Add(new ToolCall(name, parsed));
                }
                yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: list);
            }
            yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord(Name, useModel, request.PromptId, inTok, outTok, 0m, (int)sw.ElapsedMilliseconds, Math.Max(firstMs, 0), false));
        }
    }

    private static string Body(ProviderRequest r, string model)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("model", model);
            if (r.Temperature is { } temperature) w.WriteNumber("temperature", Math.Clamp(temperature, 0, 2));
            w.WriteBoolean("stream", true);
            w.WriteStartObject("stream_options"); w.WriteBoolean("include_usage", true); w.WriteEndObject();
            w.WriteStartArray("messages");
            foreach (var m in r.Messages)
            {
                // Tool results are sent as user text: our loop has no tool-call ids to pair them with.
                var role = m.Role == "tool" ? "user" : m.Role;
                w.WriteStartObject(); w.WriteString("role", role); w.WriteString("content", m.Role == "tool" ? "Tool result:\n" + m.Content : m.Content); w.WriteEndObject();
            }
            w.WriteEndArray();
            if (r.Tools is { Count: > 0 })
            {
                w.WriteStartArray("tools");
                foreach (var t in r.Tools)
                {
                    w.WriteStartObject(); w.WriteString("type", "function");
                    w.WriteStartObject("function"); w.WriteString("name", t.Name); w.WriteString("description", t.Description);
                    w.WritePropertyName("parameters"); JsonDocument.Parse(string.IsNullOrWhiteSpace(t.ParametersSchemaJson) ? "{}" : t.ParametersSchemaJson).RootElement.WriteTo(w);
                    w.WriteEndObject(); w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
