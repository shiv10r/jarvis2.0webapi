using System.Text.Json;

namespace Jarvis.Agent.Policy;

// Request shape follows docs/contracts/approvals-policy.md. Every field is nullable at the
// type level because requests may come from untrusted JSON; Evaluate denies malformed input.
public sealed record DeviceInfo(string? Id, string? Kind, bool Trusted);
public sealed record ToolInfo(string? Name, string? Tier, string? Level, bool Destructive);
// UserIntent: set by the agent loop (never the model) when the user's own words asked for this action.
public sealed record OriginInfo(string? Kind, IReadOnlyList<string>? TaintedBy, bool UserIntent = false);
public sealed record CapInfo(string? Tier, string? Level);
public sealed record AgentInfo(string? Id, int Depth, CapInfo? ParentCap);
// ReservedUsd: money held for child agents that are still running and not yet counted in UsedUsd. Required (null denies).
// The host adds a child's budget when its spawn is allowed, and when the child ends moves the real spend into UsedUsd and
// releases the rest. Evaluate and reserve under one lock per run, or two spawns can be promised the same money.
public sealed record BudgetInfo(double UsedUsd, double LimitUsd, int Steps, int MaxSteps, double? ReservedUsd);
// LiveGrants: grants minted and not yet used or expired for this user (rule: at most 1 live).
// RunningChildren: child agents of this run still running (rule: at most 4).
public sealed record RecentInfo(int DeletesLast5m, int SendsLastHour, bool NewDomain, int LiveGrants = 0, int RunningChildren = 0);
// Extension to the contract: per-project data the engine cannot know by itself.
public sealed record ProjectInfo(IReadOnlyList<string>? AllowedDomains, string? BaseBranch);

public sealed record PolicyRequest(
    string? RunId, string? CallId, string? UserId, IReadOnlyList<string>? Roles,
    DeviceInfo? Device, string? Mode, string? View, ToolInfo? Tool, JsonElement Args,
    OriginInfo? Origin, AgentInfo? Agent, BudgetInfo? Budget, RecentInfo? Recent, ProjectInfo? Project)
{
    static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web) { MaxDepth = 32 };

    public static PolicyRequest? FromJson(string json)
    {
        if (json is null || json.Length > 2_000_000) return null;
        try { return JsonSerializer.Deserialize<PolicyRequest>(json, Opts); }
        catch (JsonException) { return null; }
    }
}

public sealed record ApprovalSpec(string Kind, int TtlSeconds, IReadOnlyList<string> AllowedDevices, IReadOnlyList<string> Remaining);

public sealed record PolicyDecision(
    string Outcome, string Rule, string Reason, ApprovalSpec? Approval, string PolicyVersion,
    bool SnapshotBefore = false, bool PausesRun = false)
{
    public const string Allow = "allow", RequireApproval = "require_approval", Deny = "deny";
    public bool IsDeny => Outcome == Deny;
}
