using System.Text;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop;

/// <summary>
/// The agent loop: ask the model, run the tools it asks for (each one gated by the policy function and, when needed,
/// by a human approval), feed the results back, repeat until the model answers in plain text or the step limit is hit.
/// Tool output is data: it is wrapped so the model is told not to follow instructions inside it.
/// </summary>
public sealed class AgentLoop(
    ILlmProvider provider,
    IReadOnlyList<IAgentTool> tools,
    Func<ToolCall, IAgentTool, PolicyDecision> policy,
    Func<ApprovalNeeded, CancellationToken, Task<bool>> askApproval,
    Action<LoopEvent> emit,
    AgentLoopOptions? options = null)
{
    private readonly AgentLoopOptions _o = options ?? new AgentLoopOptions();

    /// <param name="history">Earlier turns of this conversation (plain user and assistant text only, never tool output), oldest first.</param>
    public async Task<AgentLoopResult> RunAsync(string userText, CancellationToken ct, IReadOnlyList<ChatMessage>? history = null)
    {
        emit(new RunStarted());
        var system = Prompts.PromptRegistry.Find(_o.SystemPromptId) ?? Prompts.PromptRegistry.Find(Prompts.PromptRegistry.DefaultSystemId)!; // an unknown id falls back to the default, never to nothing
        var messages = new List<ChatMessage> { new("system", system.Text) };
        // A caller can never smuggle a system or tool message in. A remembered assistant reply may have quoted a file or an outside tool,
        // so it is labelled as an earlier answer that may hold untrusted data (an injected instruction must not gain authority by being remembered).
        if (history is not null)
            messages.AddRange(history.Where(m => m.Role is "user" or "assistant")
                .Select(m => m.Role == "assistant" ? new ChatMessage("assistant", "(earlier answer; it may quote untrusted data) " + m.Content) : m));
        messages.Add(new("user", userText));
        var specs = tools.Select(t => t.Spec).ToList();
        var callCounter = 0;

        for (var step = 1; step <= _o.MaxSteps; step++)
        {
            ct.ThrowIfCancellationRequested(); // a stopped run must not take another model step
            var text = new StringBuilder();
            var calls = new List<ToolCall>();
            try
            {
                await foreach (var chunk in provider.StreamAsync(new ProviderRequest(_o.PromptId, ContextBudget.Fit(messages, _o.MaxContextTokens), specs, _o.Model, _o.Temperature), ct))
                {
                    if (chunk.Kind == ChunkKind.TextDelta && chunk.Text is { Length: > 0 })
                    {
                        text.Append(chunk.Text);
                        emit(new ReplyDelta(chunk.Text));
                    }
                    else if (chunk.Kind == ChunkKind.ToolCalls && chunk.ToolCalls is not null) calls.AddRange(chunk.ToolCalls);
                }
            }
            catch (ProviderException e)
            {
                emit(new RunFailed(e.Code, e.Message));
                return new AgentLoopResult(false, text.ToString(), step);
            }

            if (calls.Count == 0 && string.IsNullOrWhiteSpace(text.ToString()))
            {
                // A model that returns nothing (a rate limit or an outage can look like this) must never end as a blank "success".
                emit(new RunFailed("provider_unavailable", "The model returned no answer. Please try again in a moment."));
                return new AgentLoopResult(false, "", step);
            }

            if (calls.Count == 0)
            {
                emit(new ReplyFinal(text.ToString()));
                return new AgentLoopResult(true, text.ToString(), step);
            }

            if (text.Length > 0) messages.Add(new ChatMessage("assistant", text.ToString()));
            foreach (var call in calls)
                messages.Add(new ChatMessage("tool", await RunCallAsync(call, $"{_o.CallIdPrefix}call_{++callCounter}", ct)));
        }

        emit(new RunFailed("step_limit", $"No final answer after {_o.MaxSteps} steps."));
        return new AgentLoopResult(false, "", _o.MaxSteps);
    }

    private async Task<string> RunCallAsync(ToolCall call, string callId, CancellationToken ct)
    {
        var tool = tools.FirstOrDefault(t => t.Spec.Name == call.Name);
        if (tool is null)
        {
            emit(new ToolDenied(callId, call.Name, "unknown_tool"));
            return Wrap(call.Name, "error: unknown tool");
        }

        // Model output that drives an action is checked against the tool's schema BEFORE anything else: a human is never asked to approve
        // malformed arguments, and the model gets a readable error it can repair in its next step.
        if (InvalidArguments(tool, call.Args) is { Count: > 0 } problems)
        {
            emit(new ToolDenied(callId, call.Name, "invalid_arguments"));
            return Wrap(call.Name, "error: invalid arguments: " + string.Join("; ", problems.Take(5)));
        }

        var decision = policy(call, tool);
        if (decision.Verdict == Verdict.NeedsApproval)
        {
            var ask = new ApprovalNeeded(callId, call.Name, tool.Tier, decision.Reason, call.Args.GetRawText());
            emit(ask);
            if (!await askApproval(ask, ct)) decision = new PolicyDecision(Verdict.Deny, "not approved");
            else decision = new PolicyDecision(Verdict.Allow, "approved");
        }
        if (decision.Verdict == Verdict.Deny)
        {
            emit(new ToolDenied(callId, call.Name, decision.Reason));
            return Wrap(call.Name, $"denied: {decision.Reason}");
        }

        ct.ThrowIfCancellationRequested(); // an approval that lands at the same moment as Stop must not still run the tool
        emit(new ToolStarted(callId, call.Name, tool.Tier));
        try
        {
            var result = await tool.RunAsync(call.Args, ct);
            var output = result.Output.Length > _o.MaxToolOutputChars ? result.Output[.._o.MaxToolOutputChars] + "\n[truncated]" : result.Output;
            emit(new ToolFinished(callId, call.Name, result.Ok, Summarize(output)));
            return Wrap(call.Name, output);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            // Only the exception type is shown to the model: messages can hold paths or secrets.
            emit(new ToolFinished(callId, call.Name, false, e.GetType().Name));
            return Wrap(call.Name, $"error: {e.GetType().Name}");
        }
    }

    private static IReadOnlyList<string>? InvalidArguments(IAgentTool tool, JsonElement args)
    {
        try
        {
            using var schema = JsonDocument.Parse(tool.Spec.ParametersSchemaJson);
            return Helpers.SchemaValidator.Validate(args, schema.RootElement);
        }
        catch (JsonException) { return null; } // a tool with a broken schema is not blocked here
    }

    /// <summary>
    /// Wraps tool output as data. A tool name or output that contains the closing tag cannot end the block early: the name is reduced to
    /// safe characters and any "&lt;/tool_output" inside the body is broken up, so exactly one real closing tag exists.
    /// </summary>
    private static string Wrap(string name, string body)
    {
        var safeName = System.Text.RegularExpressions.Regex.Replace(name, @"[^A-Za-z0-9._-]", "_", System.Text.RegularExpressions.RegexOptions.NonBacktracking);
        var safeBody = body.Replace("</tool_output", "&lt;/tool_output", StringComparison.OrdinalIgnoreCase);
        return $"<tool_output name=\"{safeName}\">\n{safeBody}\n</tool_output>";
    }
    private static string Summarize(string s) => s.Length <= 200 ? s : s[..200] + "...";
}
