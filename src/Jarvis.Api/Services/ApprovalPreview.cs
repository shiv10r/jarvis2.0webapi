using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Services;

/// <summary>
/// What the approval card is built from. "args" is ALWAYS the exact arguments the grant is bound to (the signed grant hashes them, and the tool runs
/// with them), never rewritten. Anything extra the person should see, such as the real plan of a test run, goes under its own key.
/// </summary>
public static class ApprovalPreview
{
    public static Dictionary<string, object?> Build(Workspace workspace, string tool, string argsJson)
    {
        var preview = new Dictionary<string, object?> { ["tool"] = tool, ["args"] = argsJson };
        if (tool == "code.test") preview["plan"] = CodePlan.Describe(workspace, argsJson);
        return preview;
    }
}
