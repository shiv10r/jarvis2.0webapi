using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Jarvis.Providers.Live;

/// <summary>Gemini through streamGenerateContent (server-sent events). The key goes in the x-goog-api-key header only, never in the URL.</summary>
public sealed class GeminiProvider(HttpClient http, Func<string?> apiKey, string model = "gemini-2.0-flash", string baseUrl = "https://generativelanguage.googleapis.com/v1beta", ModelCatalog? catalog = null) : ILlmProvider
{
    public string Name => "gemini";
    public override string ToString() => "gemini";

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new ProviderException(HttpFailures.AuthFailed, "gemini has no API key", failover: true);

        var useModel = ModelChoice.For(request.Model, Name) ?? (catalog is null ? null : await catalog.GetAsync(ct)) ?? model; // the live list wins over the built-in name, which may be retired
        var url = $"{baseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(useModel)}:streamGenerateContent?alt=sse";
        using var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(Body(request), Encoding.UTF8, "application/json") };
        msg.Headers.TryAddWithoutValidation("x-goog-api-key", key);

        var sw = Stopwatch.StartNew();
        HttpResponseMessage res;
        try { res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw HttpFailures.Network(Name); }
        using (res)
        {
            if (HttpFailures.FromStatus(Name, res.StatusCode) is { } err) throw err;
            var calls = new List<ToolCall>();
            int inTok = 0, outTok = 0, firstMs = -1;
            await using var body = await res.Content.ReadAsStreamAsync(ct);
            await foreach (var data in SseReader.DataLines(body, ct))
            {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(data); } catch (JsonException) { throw new ProviderException(ErrorCodes.InvalidJson, "gemini sent invalid JSON", failover: false); }
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("usageMetadata", out var u))
                    { inTok = u.TryGetProperty("promptTokenCount", out var p) ? p.GetInt32() : inTok; outTok = u.TryGetProperty("candidatesTokenCount", out var c) ? c.GetInt32() : outTok; }
                    if (!root.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0) continue;
                    if (!cands[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts)) continue;
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var t) && t.GetString() is { Length: > 0 } text)
                        {
                            if (firstMs < 0) firstMs = (int)sw.ElapsedMilliseconds;
                            yield return new ProviderChunk(ChunkKind.TextDelta, Text: text);
                        }
                        else if (part.TryGetProperty("functionCall", out var fc) && fc.TryGetProperty("name", out var n))
                            calls.Add(new ToolCall(n.GetString()!, fc.TryGetProperty("args", out var a) ? a.Clone() : JsonDocument.Parse("{}").RootElement.Clone()));
                    }
                }
            }
            if (calls.Count > 0) yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: calls);
            yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord(Name, useModel, request.PromptId, inTok, outTok, 0m, (int)sw.ElapsedMilliseconds, Math.Max(firstMs, 0), false));
        }
    }

    private static string Body(ProviderRequest r)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            if (r.Temperature is { } temperature) { w.WriteStartObject("generationConfig"); w.WriteNumber("temperature", Math.Clamp(temperature, 0, 2)); w.WriteEndObject(); }
            var system = string.Join("\n", r.Messages.Where(m => m.Role == "system").Select(m => m.Content));
            if (system.Length > 0)
            {
                w.WriteStartObject("systemInstruction"); w.WriteStartArray("parts");
                w.WriteStartObject(); w.WriteString("text", system); w.WriteEndObject();
                w.WriteEndArray(); w.WriteEndObject();
            }
            w.WriteStartArray("contents");
            foreach (var m in r.Messages.Where(m => m.Role != "system"))
            {
                // Gemini knows only user and model; tool results are sent as user text (the loop has no call ids to pair).
                var role = m.Role == "assistant" ? "model" : "user";
                w.WriteStartObject(); w.WriteString("role", role); w.WriteStartArray("parts");
                w.WriteStartObject(); w.WriteString("text", m.Role == "tool" ? "Tool result:\n" + m.Content : m.Content); w.WriteEndObject();
                w.WriteEndArray(); w.WriteEndObject();
            }
            w.WriteEndArray();
            if (r.Tools is { Count: > 0 })
            {
                w.WriteStartArray("tools"); w.WriteStartObject(); w.WriteStartArray("functionDeclarations");
                foreach (var t in r.Tools)
                {
                    w.WriteStartObject(); w.WriteString("name", t.Name); w.WriteString("description", t.Description);
                    w.WritePropertyName("parameters"); JsonDocument.Parse(string.IsNullOrWhiteSpace(t.ParametersSchemaJson) ? "{}" : t.ParametersSchemaJson).RootElement.WriteTo(w);
                    w.WriteEndObject();
                }
                w.WriteEndArray(); w.WriteEndObject(); w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
