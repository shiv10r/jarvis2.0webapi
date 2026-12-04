namespace Jarvis.Contracts;

// Typed payloads for EventEnvelope.Data (agent-events.md, server to client).
public sealed record RunStatusData(string Status, string? Mode, string? ProjectId, string? Reason);
public sealed record TranscriptData(string UtteranceId, string Text, bool IsFinal);
public sealed record TranscriptFinalData(string UtteranceId, string Text, string Language, double Confidence, int DurationMs,
    bool Filtered, string? Command, IReadOnlyList<string> LowConfidenceActionWords);
public sealed record RouteResultData(string Mode, string Intent, double Confidence, IReadOnlyList<string> ToolHints, string PromptId, string Model);
public sealed record PlanLimits(int MaxSteps, double BudgetUsd);
public sealed record PlanStep(string Id, string Title, string Tool, string Tier, string? Level, bool NeedsApproval);
public sealed record PlanProposedData(string PlanId, string PromptId, string Summary, IReadOnlyList<PlanStep> Steps, PlanLimits Limits);
public sealed record Snapshot(string Kind, string Ref);
public sealed record StepUpdatedData(string StepId, string Status, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, Snapshot? Snapshot, StepError? Error, string? Phase = null, string? Note = null);
public sealed record StepError(string Code, string Message);
public sealed record ToolDecision(string Outcome, string Rule, string? ApprovalId);
public sealed record ToolCallData(string CallId, string Phase, string? StepId = null, string? Tool = null, string? Tier = null,
    string? Level = null, IReadOnlyDictionary<string, object?>? Args = null, string? Origin = null, string? ParentAgentId = null,
    ToolDecision? Decision = null, bool? Ok = null, int? ExitCode = null, int? DurationMs = null, string? ResultSummary = null,
    bool? Truncated = null, string? AuditId = null);
public sealed record DryRun(int Count, IReadOnlyList<string> Items, bool ItemsTruncated, string Restore);
public sealed record ApprovalRequestedData(string ApprovalId, string CallId, string StepId, string Nonce, string Kind, string Tier,
    string? Level, string Title, string Spoken, IReadOnlyDictionary<string, object?> Preview, DryRun? DryRun,
    DateTimeOffset ExpiresAt, IReadOnlyList<string> AllowedDevices, IReadOnlyList<string> Remaining);
public sealed record ApprovalResolvedData(string ApprovalId, string Status, string? Method, string? DeviceId);
public sealed record RunnerOutputData(string CallId, string Stream, int ChunkIndex, string Text, int SecretsMasked);
public sealed record RunnerStatusData(string RunnerId, bool Online, string Sandbox, bool Busy, string Version);
public sealed record ReplyDeltaData(string MessageId, string Text);
public sealed record Citation(string Id, string Source, string? Lines);
public sealed record ReplyFinalData(string MessageId, string Spoken, string Markdown, IReadOnlyList<Citation> Citations);
public sealed record VoiceStateData(string State, string? ApprovalId);
public sealed record TtsAudioData(string MessageId, int SentenceIndex, int ChunkIndex, string Mime, string Base64, bool Last, string Text, string? Kind = null);
public sealed record UsageData(string Provider, string Model, string PromptId, int InputTokens, int OutputTokens, double CostUsd,
    int LatencyMs, int FirstTokenMs, bool Failover);
public sealed record ErrorData(string Code, string Message, bool Retryable);
public sealed record JoinRunResult(bool Joined, int LastSeq);
