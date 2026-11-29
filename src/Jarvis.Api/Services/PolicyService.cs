using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed class PolicyService
{
    public const string Version = "2026-11-28.1";

    public PolicyView View(Caller caller)
    {
        var ownerMode = caller.IsOwner && caller.DeviceKind == "desktop";
        var maxTier = caller.DeviceKind == "phone" ? "T2" : "T3";
        return new PolicyView(Version,
            new PolicyMode("T0", "T2", "T2", ownerMode ? "T3" : "none", "none"),
            new PolicyDevice(caller.DeviceKind, maxTier, ownerMode),
            new PolicyLevels("auto", "auto_review", "confirm", "handoff"));
    }

    public PolicyDecision Evaluate(PolicyRequest request, Caller caller)
    {
        if (caller.IsDemo) return Deny("cap.demo", "Demo mode cannot call real tools");
        var name = request.Tool?.Name ?? "";
        var tier = request.Tool?.Tier ?? "";
        if (string.IsNullOrWhiteSpace(name) || TierRank(tier) < 0) return Deny("schema.invalid", "Unknown tool or tier");
        if (IsBlocked(name)) return Deny("blocked.git_history", "History rewrites and protected branches are blocked");
        if (IsSelfModify(name, request)) return Deny("blocked.self_modify", "Policy files are owner-edited only");

        var mode = request.Mode ?? "ask";
        if (mode == "owner" && caller.DeviceKind != "desktop") return Deny("cap.device", "Owner mode needs a desktop");
        var (maxTier, maxLevel) = Caps(mode);
        if (TierRank(tier) > TierRank(maxTier)) return Deny("cap.mode", "Tier above mode cap");
        var level = request.Tool?.Level;
        if (level == "A3") return Deny("level.A3.handoff", "A3 actions are handed off to the owner");
        if (LevelRank(level) > LevelRank(maxLevel)) return Deny("cap.mode", "Level above mode cap");
        if (level == "A2") return Require("tap", "A2 send needs an exact preview");
        if (tier == "T2") return Require("tap_voice", "T2 has external effects");
        return new PolicyDecision("allow", "policy.tier.allow", null, "Automatic within caps", Version);
    }

    private static PolicyDecision Deny(string rule, string reason) =>
        new("deny", rule, null, reason, Version);

    private static PolicyDecision Require(string kind, string reason) =>
        new("require_approval", "tier." + kind + ".confirm",
            new PolicyApproval(kind, 120, ["any_trusted"]), reason, Version);

    private static (string Tier, string Level) Caps(string mode) => mode switch
    {
        "code" or "build" => ("T2", "A1"),
        "owner" => ("T3", "A2"),
        "ask" or _ => ("T0", "A0")
    };

    private static int TierRank(string tier) => tier switch
    {
        "T0" => 0, "T1" => 1, "T2" => 2, "T3" => 3, _ => -1
    };

    private static int LevelRank(string? level) => level switch
    {
        null => -1, "A0" => 0, "A1" => 1, "A2" => 2, "A3" => 3, _ => 4
    };

    private static bool IsBlocked(string name) =>
        name.Contains("force", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("delete_branch", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("history_rewrite", StringComparison.OrdinalIgnoreCase);

    private static bool IsSelfModify(string name, PolicyRequest request)
    {
        if (name.Contains("policy", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("allowlist", StringComparison.OrdinalIgnoreCase)) return true;
        var args = request.Args.ValueKind == System.Text.Json.JsonValueKind.Undefined ? "" : request.Args.GetRawText();
        return args.Contains("policy.json", StringComparison.OrdinalIgnoreCase) ||
               args.Contains("allow-list", StringComparison.OrdinalIgnoreCase) ||
               args.Contains("guard", StringComparison.OrdinalIgnoreCase);
    }
}
