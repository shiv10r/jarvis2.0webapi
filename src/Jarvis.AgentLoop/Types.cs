using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop;

/// <summary>A tool the agent can call. Tools never decide their own permission: the policy function does.</summary>
public interface IAgentTool
{
    ToolSpec Spec { get; }
    /// <summary>Policy tier of this tool, for example "T0" (read only) or "T2" (needs confirmation).</summary>
    string Tier { get; }
    Task<ToolResult> RunAsync(JsonElement args, CancellationToken cancellationToken);
}

public sealed record ToolResult(bool Ok, string Output);

public enum Verdict { Allow, NeedsApproval, Deny }

public sealed record PolicyDecision(Verdict Verdict, string Reason);

/// <summary>Typed events the loop emits. The API layer maps them to the agent-events.md envelopes.</summary>
public abstract record LoopEvent;
public sealed record RunStarted : LoopEvent;
public sealed record ReplyDelta(string Text) : LoopEvent;
public sealed record ToolStarted(string CallId, string Name, string Tier) : LoopEvent;
public sealed record ToolFinished(string CallId, string Name, bool Ok, string Summary) : LoopEvent;
public sealed record ToolDenied(string CallId, string Name, string Reason) : LoopEvent;
public sealed record ApprovalNeeded(string CallId, string Name, string Tier, string Reason, string ArgsJson) : LoopEvent;
public sealed record ReplyFinal(string Text) : LoopEvent;
public sealed record RunFailed(string Code, string Message) : LoopEvent;

// PromptId names the request for fixtures and usage records. SystemPromptId picks which registered system prompt the model is given.
public sealed record AgentLoopOptions(int MaxSteps = 14, int MaxToolOutputChars = 8000, string PromptId = "agent@1", string SystemPromptId = Prompts.PromptRegistry.DefaultSystemId, string? Model = null, string CallIdPrefix = "", int MaxContextTokens = 24_000, double? Temperature = null);

public sealed record AgentLoopResult(bool Succeeded, string FinalText, int Steps);
