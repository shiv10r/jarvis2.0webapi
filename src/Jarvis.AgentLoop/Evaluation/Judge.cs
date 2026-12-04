using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Helpers;
using Jarvis.AgentLoop.Prompts;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Evaluation;

public sealed record Judgement(int Score, bool Passed, IReadOnlyList<string> Reasons);

/// <summary>LLM-as-judge: grades one answer against a rubric. A judge answer that does not match the schema gives no score; it is never guessed.</summary>
public sealed class Judge(ILlmProvider provider, string? model = null)
{
    private const string Schema = """{"type":"object","required":["score","verdict","reasons"],"properties":{"score":{"type":"integer","minimum":1,"maximum":5},"verdict":{"type":"string","enum":["pass","fail"]},"reasons":{"type":"array","items":{"type":"string","maxLength":400}}}}""";

    public async Task<Judgement?> ScoreAsync(string question, string rubric, string answer, CancellationToken ct)
    {
        var data = (answer.Length <= 8000 ? answer : answer[..8000]).Replace("</tool_output", "&lt;/tool_output", StringComparison.OrdinalIgnoreCase);
        var user = $"Question: {question}\nRubric: {rubric}\n\n<tool_output name=\"answer\">\n{data}\n</tool_output>";
        var request = new ProviderRequest(PromptRegistry.JudgeId, [new ChatMessage("system", PromptRegistry.Find(PromptRegistry.JudgeId)!.Text), new ChatMessage("user", user)], null, model);
        var text = new StringBuilder();
        await foreach (var chunk in provider.StreamAsync(request, ct))
            if (chunk.Kind is ChunkKind.TextDelta or ChunkKind.Json && text.Length < 8000) text.Append(chunk.Text);
        try
        {
            var raw = text.ToString().Trim().Trim('`');
            if (raw.StartsWith("json", StringComparison.OrdinalIgnoreCase)) raw = raw[4..];
            using var doc = JsonDocument.Parse(raw);
            using var schema = JsonDocument.Parse(Schema);
            if (SchemaValidator.Validate(doc.RootElement, schema.RootElement).Count > 0) return null;
            var root = doc.RootElement;
            return new Judgement(root.GetProperty("score").GetInt32(), root.GetProperty("verdict").GetString() == "pass",
                root.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!).Take(5).ToList());
        }
        catch (JsonException) { return null; }
    }
}
