using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jarvis.Contracts;

// REST DTOs (api-routes.md). Serialized camelCase with Json.Options.
public sealed record HealthResponse(string Status, string Version, string Environment, DateTimeOffset Time);
public sealed record RunInput(string Kind, string? Text = null, string? UtteranceId = null);
public sealed record CreateRunRequest(string? ClientRequestId, string? ProjectId, string? Mode, RunInput? Input, string? ConversationId = null);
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
public sealed record CreateProjectRequest(string? Name, string? RunnerId, ProjectSource? Source, string? BaseBranch);
public sealed record PatchProjectRequest(ProjectCommands? Commands, string? BaseBranch);
public sealed record RunnerInfo(string Id, string Name, string Os, bool Online, DateTimeOffset? LastSeenAt, string Sandbox);
public sealed record ApprovalProof(string Method, string? UtteranceId = null, int? SpokenCount = null, string? Pin = null);
public sealed record ApprovalDecisionRequest(string Decision, string? Nonce, ApprovalProof? Proof);
public sealed record AuditActor(string Kind, string Id);
public sealed record AuditEntry(string Id, DateTimeOffset At, string? RunId, AuditActor Actor, string Kind, string? Tool,
    string? Tier, string? Decision, string Summary, string? ApprovalId, Snapshot? Restore);
public sealed record GrantView(string Id, DateTimeOffset ExpiresAt, bool SingleUse);
public sealed record ApprovalDecisionResponse(string Status, string? ApprovalId, GrantView? Grant,
    IReadOnlyList<string>? Remaining);
public sealed record ApprovalView(string Id, string RunId, string CallId, string StepId, string Nonce, string Kind,
    string Tier, string? Level, string Title, string Spoken, IReadOnlyDictionary<string, object?> Preview,
    DryRun? DryRun, DateTimeOffset ExpiresAt, IReadOnlyList<string> AllowedDevices, IReadOnlyList<string> Remaining,
    string Status);
public sealed record PairingCodeResponse(string Code, string QrPayload, DateTimeOffset ExpiresAt);
public sealed record PairRunnerRequest(string? Code, string? Name, string? Os, string? Version);
public sealed record PairRunnerResponse(string RunnerId, string RunnerToken);
public sealed record UndoRunRequest(string? StepId);
public sealed record UndoRunResponse(string UndoStepId);
public sealed record PolicyMode(string Ask, string Code, string Build, string Owner, string Demo);
public sealed record PolicyDevice(string Kind, string MaxTier, bool OwnerMode);
public sealed record PolicyLevels(
    [property: JsonPropertyName("A0")] string A0,
    [property: JsonPropertyName("A1")] string A1,
    [property: JsonPropertyName("A2")] string A2,
    [property: JsonPropertyName("A3")] string A3);
public sealed record PolicyView(string Version, PolicyMode Mode, PolicyDevice Device, PolicyLevels Levels);
public sealed record PolicyDeviceRequest(string? Id, string? Kind, bool? Trusted);
public sealed record PolicyToolRequest(string? Name, string? Tier, string? Level, bool? Destructive);
public sealed record PolicyRequest(string? RunId, string? CallId, string? UserId, IReadOnlyList<string>? Roles,
    PolicyDeviceRequest? Device, string? Mode, string? View, PolicyToolRequest? Tool, JsonElement Args,
    JsonElement Origin, JsonElement Agent, JsonElement Budget, JsonElement Recent);
public sealed record PolicyApproval(string Kind, int TtlSeconds, IReadOnlyList<string> AllowedDevices);
public sealed record PolicyDecision(string Outcome, string Rule, PolicyApproval? Approval, string Reason,
    string PolicyVersion);
