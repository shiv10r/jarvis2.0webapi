using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

/// <summary>
/// Load-time checks. Anything missing, unknown or looser than the contract's hard rules throws,
/// so a damaged or careless edit stops the host instead of silently allowing more.
/// </summary>
public sealed partial class PolicyConfig
{
    static readonly string[] ModeNames = ["ask", "code", "build", "owner", "demo", "personal"];
    static readonly string[] DeviceKinds = ["phone", "tablet", "desktop"];
    static readonly string[] Kinds = ["tap", "tap_voice", "tap_count", "pin", "pin_second_device"];
    const int MaxApprovalTtl = 300;   // GrantVerifier refuses longer lifetimes

    static void Need(bool ok, string what) { if (!ok) throw new InvalidDataException("policy: " + what); }

    void Validate()
    {
        Need(!string.IsNullOrWhiteSpace(Version), "version missing");
        CheckSections();
        CheckHardRules();
        CompilePatterns();
        CheckSecretSamples();
        foreach (var (name, t) in Tools) CheckTool(name, t);
    }

    void CheckSections()
    {
        Need(Modes != null && Devices != null && HandsFree != null && Approvals != null && TierRules != null && LevelRules != null
            && DeletePolicies != null && Limits != null && Domains != null && Types != null && HostAllowedCommands != null, "null section");
        foreach (var m in ModeNames) Need(Modes!.ContainsKey(m), "mode " + m);
        foreach (var d in DeviceKinds) Need(Devices!.ContainsKey(d), "device " + d);
        foreach (var k in Kinds) Need(Approvals!.ContainsKey(k), "approval " + k);
        for (var i = 0; i <= 3; i++) Need(TierRules!.ContainsKey("T" + i) && LevelRules!.ContainsKey("A" + i), "tier or level rule " + i);
        foreach (var p in new[] { "layered", "strict", "simple" }) Need(DeletePolicies!.ContainsKey(p), "delete policy " + p);
        Need(DeletePolicy != null && DeletePolicies!.ContainsKey(DeletePolicy), "deletePolicy unknown");
        Need(Tools is { Count: > 0 } && AllowedBinaries is { Count: > 0 } && ProtectedBranches is { Count: > 0 }, "tools, binaries or branches empty");
        Need(HandsFree!.Views.Count > 0, "hands-free views empty");
        foreach (var l in PatternLists()) Need(l is { Count: > 0 }, "empty pattern list");
        foreach (var (name, m) in Modes!)
        {
            Ranks.Tier(m.MaxTier); Ranks.Level(m.MaxLevel);
            Need(name == name.ToLowerInvariant(), "mode name " + name);
        }
        foreach (var d in Devices!.Values) { Ranks.Tier(d.MaxTier); Ranks.Level(d.MaxLevel); }
        Ranks.Tier(HandsFree.MaxTier); Ranks.Level(HandsFree.MaxLevel);
        Need(Limits!.RegexTimeoutMs > 0 && Limits.BulkDeleteThreshold > 1 && Limits.AnomalyBudgetFraction is > 0 and <= 1, "limits out of range");
    }

    // Contract rules the file may make stricter but never looser.
    void CheckHardRules()
    {
        foreach (var (name, k) in Approvals)
        {
            Need(k.Ttl is > 0 and <= MaxApprovalTtl && k.Remaining.Count > 0, "approval " + name);
            Need(name == "tap_voice" || k.Rank > Approvals["tap_voice"].Rank, "tap_voice must be the weakest approval");
        }
        Need(Approvals["tap_voice"].Rank > 0, "approval rank");
        foreach (var v in TierRules.Values.Concat(LevelRules.Values).Concat(DeletePolicies.Values.SelectMany(d => new[] { d.Single, d.Bulk })))
            Need(v == "allow" || v == "deny" || Approvals.ContainsKey(v), "rule value " + v);
        Need(TierRules["T2"] != "allow", "T2 needs an approval");
        Need(TierRules["T3"] is "pin" or "pin_second_device" or "deny", "T3 needs a PIN");
        Need(LevelRules["A2"] is not ("allow" or "tap_voice"), "A2 needs a tap; voice cannot approve it");
        Need(LevelRules["A3"] == "deny", "A3 is never executed");
        foreach (var d in DeletePolicies.Values)
            Need(d.Single is not ("allow" or "tap_voice") && d.Bulk is not ("allow" or "tap_voice"), "a delete is never automatic or voice only");
        Need(ProtectedBranches.Contains("main") && ProtectedBranches.Contains("devlop01"), "main and devlop01 are protected");
    }

    IEnumerable<List<PatternRule>> PatternLists()
        => [BlockedCommands, BlockedArgs, SelfModifyPaths, SelfModifyCommands, SecretPaths, PasswordStorePaths];

    // Samples and patterns must cover each other, or a new secret pattern would be missed by wildcards.
    void CheckSecretSamples()
    {
        Need(SecretSamples is { Count: > 0 }, "secret samples empty");
        foreach (var s in SecretSamples)
            Need(!string.IsNullOrEmpty(s) && s == TextNorm.SoftPath(s) && SecretPaths.Any(p => p.Compiled!.IsMatch(s)), "secret sample " + s);
        foreach (var p in SecretPaths)
            Need(SecretSamples.Any(s => p.Compiled!.IsMatch(s)), "secret pattern without a sample: " + p.Re);
    }

    void CompilePatterns()
    {
        var timeout = TimeSpan.FromMilliseconds(Limits.RegexTimeoutMs);
        foreach (var p in PatternLists().SelectMany(l => l))
        {
            Need(!string.IsNullOrWhiteSpace(p.Re) && !string.IsNullOrWhiteSpace(p.Rule), "pattern without re or rule");
            p.Compiled = new Regex(p.Re, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, timeout);
            if (p.Tools != null) foreach (var t in p.Tools) Need(Tools.ContainsKey(t), "pattern names unknown tool " + t);
        }
    }

    void CheckTool(string name, ToolDef t)
    {
        Ranks.Tier(t.Tier);
        if (t.Level != null) Ranks.Level(t.Level);
        if (t.CapLevel != null) Ranks.Level(t.CapLevel);
        t.Schema = ArgSpec.ParseObject(t.Args, Types, Limits);
        var referenced = t.PathArgs.Concat(t.HostPathArgs).Concat(t.GlobArgs).Concat(t.RefArgs).Concat(t.UrlArgs).Concat(t.CommandArgs)
            .Concat(t.CommandExtraArgs).Concat(t.Escalate.Keys).Concat(t.BranchArg is null ? [] : [t.BranchArg]);
        foreach (var a in referenced) Need(t.Args.ContainsKey(a), $"{name}: arg {a} not in schema");
        foreach (var e in t.Escalate.Values) { if (e.Tier != null) Ranks.Tier(e.Tier); if (e.Level != null) Ranks.Level(e.Level); }
        Need(t.CommandMode is null or "sandbox" or "host", name + ": commandMode");
        Need((t.CommandArgs.Count > 0) == (t.CommandMode != null), name + ": commandArgs and commandMode go together");
        Need(t.CommandExtraArgs.Count == 0 || t.CommandMode == "sandbox", name + ": commandExtraArgs need a sandbox command");
        Need(t.Domains is null or "web" or "runner", name + ": domains");
        Need(!t.Handoff || t.CapLevel != null, name + ": handoff needs capLevel");
    }
}
