using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Services;

/// <summary>
/// What the approval card is built from. "args" is ALWAYS the exact arguments the grant is bound to (the signed grant hashes them, and the tool runs
/// with them), never rewritten. Anything extra the person should see, such as the real plan of a test run, goes under its own key.
/// </summary>
public static class ApprovalPreview
{
    /// <summary>
    /// The card of a live run. For code.test and git.commit the fingerprint of what the card shows goes into <paramref name="plans"/>,
    /// so the tool refuses anything else.
    /// </summary>
    public static async Task<Dictionary<string, object?>> BuildAsync(Workspace workspace, PlanGuard plans, string tool, string argsJson, CancellationToken ct)
    {
        if (tool == "code.test") plans.Record(argsJson, CodePlan.Hash(workspace, argsJson)); // the same moment the card is built
        var preview = Build(workspace, tool, argsJson);
        if (tool == "git.commit")
        {
            var commit = await GitCommitPlan.BuildAsync(workspace, argsJson, ct);
            plans.Record(argsJson, commit.Hash);
            preview["plan"] = commit.Text;
        }
        return preview;
    }

    public static Dictionary<string, object?> Build(Workspace workspace, string tool, string argsJson)
    {
        var preview = new Dictionary<string, object?> { ["tool"] = tool, ["args"] = argsJson };
        if (tool == "code.test") preview["plan"] = CodePlan.Describe(workspace, argsJson);
        if (tool == "workflow.plan") preview["plan"] = DescribeBuild(argsJson);
        return preview;
    }

    /// <summary>One short line per step, so every step and every file fits on the card.</summary>
    private static string DescribeBuild(string argsJson)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
        var lines = new List<string> { doc.RootElement.GetProperty("summary").GetString() ?? "" };
        var number = 0;
        foreach (var task in doc.RootElement.GetProperty("tasks").EnumerateArray())
        {
            lines.Add($"{++number}. {task.GetProperty("title").GetString()}");
            lines.Add("   files: " + string.Join(", ", task.GetProperty("files").EnumerateArray().Select(f => f.GetString())));
        }
        return string.Join('\n', lines);
    }
}
