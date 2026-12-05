using System.Text.Json;

namespace Jarvis.Agent.Policy;

/// <summary>
/// Everything about a tool call that only the server may say: who asks, from which device and view, what the
/// model read (origin and taint), the counters, the budget (with child reservations) and the parent cap.
/// The host fills it from its own state. No value in it may be copied from model output.
/// </summary>
public sealed record ServerContext(
    string RunId, string CallId, string UserId, IReadOnlyList<string> Roles,
    DeviceInfo Device, string Mode, string View,
    OriginInfo Origin, AgentInfo Agent, BudgetInfo Budget, RecentInfo Recent, ProjectInfo? Project);

/// <summary>
/// The one way to turn a model's tool call into a policy request. The model supplies only a tool name and an
/// argument object; both stay inside <see cref="PolicyRequest.Tool"/> and <see cref="PolicyRequest.Args"/>.
/// Arguments are never read for server fields, and unknown argument names fail the tool's schema.
/// </summary>
public static class PolicyRequestBuilder
{
    public static PolicyRequest Build(PolicyConfig config, ServerContext server, string? toolName, JsonElement toolArgs)
    {
        // Tier and level are left unclaimed and "destructive" comes from the registry, never from the model.
        var destructive = toolName != null && config.Tools.TryGetValue(toolName, out var def) && def.Destructive;
        var args = toolArgs.ValueKind == JsonValueKind.Undefined ? default : toolArgs.Clone();
        return new PolicyRequest(server.RunId, server.CallId, server.UserId, server.Roles, server.Device, server.Mode, server.View,
            new ToolInfo(toolName, null, null, destructive), args, server.Origin, server.Agent, server.Budget, server.Recent, server.Project);
    }
}

public sealed partial class PolicyEngine
{
    /// <summary>Entry point for the agent loop: server state and the model's call are passed separately.</summary>
    public PolicyDecision EvaluateCall(ServerContext? server, string? toolName, JsonElement toolArgs)
    {
        if (server is null) return Deny("schema.invalid", "Missing server context.");
        try { return Evaluate(PolicyRequestBuilder.Build(_c, server, toolName, toolArgs)); }
        catch (Exception) { return Deny("default", "The request could not be evaluated safely."); }
    }
}
