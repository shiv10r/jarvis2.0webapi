namespace Jarvis.Contracts;

// REST DTOs (api-routes.md). Serialized camelCase with Json.Options.
public sealed record HealthResponse(string Status, string Version, string Environment, DateTimeOffset Time);
public sealed record RunInput(string Kind, string? Text = null, string? UtteranceId = null);
public sealed record CreateRunRequest(string? ClientRequestId, string? ProjectId, string? Mode, RunInput? Input);
public sealed record CreateRunResponse(string RunId, string Status, string? Mode, string HubGroup);
public sealed record Usage(int InputTokens, int OutputTokens, double CostUsd, int LatencyMs);
public sealed record RunSummary(string Id, string? ProjectId, string? Mode, string Status, string Title,
    DateTimeOffset CreatedAt, DateTimeOffset? EndedAt, Usage? Usage);
public sealed record RunDetail(string Id, string? ProjectId, string? Mode, string Status, string Title,
    DateTimeOffset CreatedAt, DateTimeOffset? EndedAt, Usage? Usage, PlanProposedData? Plan,
    IReadOnlyList<StepUpdatedData> Steps, string? Branch);
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);
public sealed record EventsPage(IReadOnlyList<EventEnvelope> Items, int NextSeq);
public sealed record StopRunRequest(string? Reason);
public sealed record StopRunResponse(string Status);
public sealed record Problem(string Type, string Title, int Status, string Code, string? TraceId, string? Detail,
    IReadOnlyDictionary<string, string[]>? Errors = null);
public sealed record UserInfo(string Id, string DisplayName, IReadOnlyList<string> Roles);
public sealed record DeviceInfo(string Id, string Kind, bool Trusted);
public sealed record MeResponse(UserInfo User, DeviceInfo Device, IReadOnlyList<string> AllowedModes);
public sealed record ProjectSource(string Kind, string? Repo = null, string? Path = null);
public sealed record ProjectCommands(string? Build, string? Test, bool Confirmed);
public sealed record Project(string Id, string Name, string RunnerId, ProjectSource Source, string BaseBranch,
    IReadOnlyList<string> Stack, ProjectCommands Commands, string? GroupId, DateTimeOffset CreatedAt);
public sealed record RunnerInfo(string Id, string Name, string Os, bool Online, DateTimeOffset? LastSeenAt, string Sandbox);
public sealed record ApprovalProof(string Method, string? UtteranceId = null, int? SpokenCount = null, string? Pin = null);
public sealed record ApprovalDecisionRequest(string Decision, string? Nonce, ApprovalProof? Proof);
public sealed record AuditActor(string Kind, string Id);
public sealed record AuditEntry(string Id, DateTimeOffset At, string? RunId, AuditActor Actor, string Kind, string? Tool,
    string? Tier, string? Decision, string Summary, string? ApprovalId, Snapshot? Restore);
