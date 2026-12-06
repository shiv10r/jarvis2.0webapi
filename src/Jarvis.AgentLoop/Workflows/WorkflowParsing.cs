using System.Text.Json;
using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Workflows;

/// <summary>Model output that drives the workflow is schema checked here. Anything else is refused with readable problems.</summary>
public static class WorkflowParsing
{
    private const string PlanSchema = """{"type":"object","required":["summary","tasks"],"properties":{"summary":{"type":"string","maxLength":400},"reply":{"type":"string","maxLength":600},"tasks":{"type":"array","items":{"type":"object","required":["title","detail","files"],"properties":{"title":{"type":"string","minLength":1,"maxLength":120},"detail":{"type":"string","maxLength":2000},"files":{"type":"array","items":{"type":"string","minLength":1,"maxLength":200}}}}}}}""";
    private const string ReviewSchema = """{"type":"object","required":["approved","issues"],"properties":{"approved":{"type":"boolean"},"issues":{"type":"array","items":{"type":"string","maxLength":400}}}}""";

    public static WorkflowPlan? Plan(string raw, int maxTasks, out string problems)
    {
        if (Checked(raw, PlanSchema, out problems) is not { } root) return null;
        var tasks = root.GetProperty("tasks").EnumerateArray().Select(t => new PlanTask(
            t.GetProperty("title").GetString()!, t.GetProperty("detail").GetString()!,
            t.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).Take(20).ToList())).ToList();
        var reply = root.TryGetProperty("reply", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()!.Trim() : "";
        if (tasks.Count == 0 && reply.Length > 0) return new WorkflowPlan(root.GetProperty("summary").GetString()!, tasks, reply); // nothing to build: a direct answer
        if (tasks.Count == 0 || tasks.Count > maxTasks) { problems = $"tasks must hold 1 to {maxTasks} entries, or be empty with a reply"; return null; }
        return new WorkflowPlan(root.GetProperty("summary").GetString()!, tasks);
    }

    public static (bool Approved, IReadOnlyList<string> Issues)? Review(string raw, out string problems)
    {
        if (Checked(raw, ReviewSchema, out problems) is not { } root) return null;
        return (root.GetProperty("approved").GetBoolean(), root.GetProperty("issues").EnumerateArray().Select(i => i.GetString()!).Take(10).ToList());
    }

    private static JsonElement? Checked(string raw, string schemaJson, out string problems)
    {
        try
        {
            using var doc = JsonDocument.Parse(Unfence(raw));
            using var schema = JsonDocument.Parse(schemaJson);
            var errors = SchemaValidator.Validate(doc.RootElement, schema.RootElement);
            problems = string.Join("; ", errors.Take(5));
            return errors.Count == 0 ? doc.RootElement.Clone() : null;
        }
        catch (JsonException) { problems = "the answer was not JSON"; return null; }
    }

    private static string Unfence(string raw)
    {
        var s = raw.Trim();
        if (!s.StartsWith("```", StringComparison.Ordinal)) return s;
        var start = s.IndexOf('\n');
        var end = s.LastIndexOf("```", StringComparison.Ordinal);
        return start < 0 || end <= start ? s : s[(start + 1)..end].Trim();
    }
}
