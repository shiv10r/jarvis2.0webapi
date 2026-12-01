using System.Text.Json;

namespace Jarvis.Agent.Policy;

public sealed partial class PolicyEngine
{
    readonly record struct Verdict(string Kind, string Rule, string Reason);

    int KindRank(string kind) => kind == "allow" ? 0 : kind == "deny" ? 100 : _c.Approvals[kind].Rank;

    // 4. Mode and device cap, 5. demo.
    PolicyDecision? CheckCaps(Ctx c)
    {
        var r = c.R;
        if (!_c.Modes.TryGetValue(c.Mode, out var mode)) return Deny("cap.mode", "Unknown mode.");
        if (mode.Reserved) return Deny("cap.mode", "This mode is not available yet.");
        var roles = r.Roles ?? [];
        var demoRole = roles.Any(x => string.Equals(x, "demo", StringComparison.OrdinalIgnoreCase));
        if (mode.Demo || demoRole)
        {
            if (!mode.Demo) return Deny("cap.demo", "Demo users can only use demo mode.");
            return c.T.Mock ? null : Deny("cap.demo", "Demo mode only runs mock tools.");
        }
        var kind = r.Device!.Kind ?? "";
        if (!_c.Devices.TryGetValue(kind, out var dev)) return Deny("cap.device", "Unknown device kind.");
        if (!r.Device.Trusted) return Deny("cap.device", "Unpaired or signed-out devices get demo mode only.");
        if (mode.RequiresRole != null && !roles.Contains(mode.RequiresRole, StringComparer.Ordinal)) return Deny("cap.mode", "Your role cannot use this mode.");
        if (mode.RequiresTrustedDesktop && kind != "desktop") return Deny("cap.device", "This mode is desktop only.");

        var caps = new List<(int Tier, int Level, string Rule, string Who)>
        {
            (Ranks.Tier(mode.MaxTier), Ranks.Level(mode.MaxLevel), "cap.mode", "mode"),
            (Ranks.Tier(dev.MaxTier), Ranks.Level(dev.MaxLevel), "cap.device", "device"),
        };
        var view = r.View;
        if (!string.IsNullOrEmpty(view) && view != "default")
        {
            if (!_c.HandsFree.Views.Contains(view, StringComparer.Ordinal)) return Deny("cap.device", "Unknown view.");
            caps.Add((Ranks.Tier(_c.HandsFree.MaxTier), Ranks.Level(_c.HandsFree.MaxLevel), "cap.device", "hands-free view"));
        }
        var pc = r.Agent!.ParentCap;
        if (pc != null)
        {
            try { caps.Add((pc.Tier == null ? 3 : Ranks.Tier(pc.Tier), pc.Level == null ? 3 : Ranks.Level(pc.Level), "cap.parent", "parent agent")); }
            catch (InvalidDataException) { return Deny("schema.invalid", "Bad parent cap."); }
        }
        c.CapT = caps.Min(x => x.Tier);
        c.CapL = caps.Min(x => x.Level);
        foreach (var cap in caps)
        {
            if (c.Tier > cap.Tier) return Deny(cap.Rule, $"{c.Name} needs {Ranks.TierName(c.Tier)}, above the {cap.Who} limit.");
            if (c.Level >= 0 && c.CapLevel >= 0 && Math.Max(c.Level, c.CapLevel) > cap.Level)
                return Deny(cap.Rule, $"{c.Name} needs {Ranks.LevelName(Math.Max(c.Level, c.CapLevel))}, above the {cap.Who} limit.");
        }
        return c.Name switch { "agent.spawn" => CheckSpawn(c), "plan.create" => CheckPlan(c), _ => null };
    }

    PolicyDecision? CheckSpawn(Ctx c)
    {
        if (c.R.Agent!.Depth >= _c.Limits.MaxAgentDepth) return Deny("cap.depth", "Agents cannot nest any deeper.");
        var left = c.R.Budget!.LimitUsd - c.R.Budget.UsedUsd;
        if (c.Args.TryGetProperty("budgetUsd", out var b) && b.GetDouble() > left) return Deny("budget.share", "Child budget exceeds what is left.");
        foreach (var n in Strings(c.Args, "tools"))
        {
            if (!_c.Tools.TryGetValue(n, out var t)) return Deny("schema.invalid", "Child asked for an unknown tool.");
            if (Ranks.Tier(t.Tier) > c.CapT || Ranks.Level(t.CapLevel ?? t.Level) > c.CapL) return Deny("cap.parent", "Child tools exceed the parent cap.");
        }
        return null;
    }

    PolicyDecision? CheckPlan(Ctx c)
    {
        foreach (var step in c.Args.GetProperty("steps").EnumerateArray())
        {
            if (!_c.Tools.TryGetValue(step.GetProperty("tool").GetString()!, out var t)) return Deny("schema.invalid", "Plan names an unknown tool.");
            var tiers = new[] { t.Tier }.Concat(t.Escalate.Values.Select(e => e.Tier).OfType<string>()).ToList();
            var levels = new[] { t.Level }.Concat(t.Escalate.Values.Select(e => e.Level)).ToList();
            var tier = step.TryGetProperty("tier", out var ti) && ti.ValueKind == JsonValueKind.String ? ti.GetString() : t.Tier;
            var level = step.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.String ? lv.GetString() : t.Level;
            if (tier is null || level is null || !tiers.Contains(tier) || (level != t.Level && !levels.Contains(level))) return Deny("schema.invalid", "Plan step tier or level does not match the registry.");
            if (tiers.Max(Ranks.Tier) > c.CapT) return Deny("cap.mode", "Plan step is above the mode cap.");
        }
        return null;
    }

    // 7. Taint: destructive, A2+ and T3 calls driven by tool output or retrieved text are denied.
    PolicyDecision? CheckTaint(Ctx c)
    {
        if (!(c.Destructive || c.Level >= 2 || c.Tier >= 3)) return null;
        var o = c.R.Origin!;
        var kind = (o.Kind ?? "").Trim().ToLowerInvariant();
        if (kind != "user" && kind != "model")
            return Deny("taint.injection", "Actions requested by tool output or documents are ignored.");
        if (c.Tainted && !o.UserIntent)
            return Deny("taint.injection", "This action was suggested by text Jarvis read, not by you.");
        return null;
    }

    // 8. Budgets and rates.
    PolicyDecision? CheckBudgetsAndRates(Ctx c, Verdict table)
    {
        var b = c.R.Budget!; var rc = c.R.Recent!; var lim = _c.Limits;
        if (c.R.Agent!.Depth > lim.MaxAgentDepth) return Deny("budget.depth", "Agent depth limit reached.");
        if (b.LimitUsd <= 0 || b.UsedUsd >= b.LimitUsd) return Deny("budget.cost", "The run's cost limit is reached.");
        if (b.Steps >= b.MaxSteps) return Deny("budget.steps", "The run's step limit is reached.");
        if (c.Destructive && rc.DeletesLast5m >= lim.DestructivePer5m) return Deny("rate.destructive", "One destructive action per 5 minutes.");
        if (c.Level >= 2 && rc.SendsLastHour >= lim.SendsPerHour) return Deny("rate.sends", "Hourly send limit reached.");
        if (table.Kind != "allow" && table.Kind != "deny" && rc.LiveGrants >= lim.MaxLiveGrants)
            return Deny("rate.live_grant", "Another approval is still open; finish or cancel it first.");
        return null;
    }

    // 10. Tier/level rule table, delete policy; stricter rule wins.
    Verdict RuleTable(Ctx c)
    {
        var best = new Verdict("deny", "default", "No rule allows this action.");
        if (!_c.TierRules.TryGetValue("T" + c.Tier, out var tk)) return best;
        best = Rate(tk, $"tier.T{c.Tier}.{c.Mode}", "tier rule");
        if (c.Level >= 0)
        {
            if (!_c.LevelRules.TryGetValue("A" + c.Level, out var lk)) return new("deny", "default", "No rule allows this action.");
            var l = Rate(lk, $"level.A{c.Level}", "level rule");
            if (KindRank(l.Kind) > KindRank(best.Kind)) best = l;
        }
        if (c.Destructive)
        {
            var dv = DeleteVerdict(c);
            if (KindRank(dv.Kind) > KindRank(best.Kind) || dv.Kind == "deny") best = dv;
        }
        return best;
    }

    Verdict Rate(string kind, string rule, string what)
    {
        if (kind == "allow") return new("allow", rule.Split('.')[0] + "." + rule.Split('.')[1] + ".allow", "Allowed automatically.");
        if (kind == "deny") return new("deny", rule + ".deny", $"The {what} blocks this action.");
        return new(kind, rule + "." + (kind == "tap_voice" ? "confirm" : kind), Reasons.For(kind));
    }

    Verdict DeleteVerdict(Ctx c)
    {
        var paths = Strings(c.Args, "paths").ToList();
        if (paths.Any(p => TextNorm.SoftPath(p) is "" or "."))
            return new("deny", "blocked.delete_workspace", "Deleting a whole project workspace is not an agent action.");
        var th = _c.Limits.BulkDeleteThreshold;
        var count = c.Args.TryGetProperty("confirmCount", out var cc) && cc.TryGetInt64(out var n) ? n : 0;
        var bulk = paths.Count >= th || count >= th
            || paths.Any(p => p.EndsWith('/') || p.EndsWith('\\') || !TextNorm.SoftPath(p).Split('/')[^1].Contains('.'));
        var rule = _c.DeletePolicies[_c.DeletePolicy];
        var kind = bulk ? rule.Bulk : rule.Single;
        var id = $"delete.{(bulk ? "bulk" : "single")}.{(kind == "deny" ? "deny" : kind)}";
        return kind == "deny"
            ? new("deny", id, "The owner's delete policy does not allow the agent to delete here; here is the list to do by hand.")
            : new(kind, id, Reasons.For(kind));
    }

    // 9. Anomaly pause, then build the decision for the table verdict (10) or default deny (11).
    PolicyDecision ApplyAnomalyAndFinish(Ctx c, Verdict v)
    {
        if (v.Kind == "deny") return Deny(v.Rule, v.Reason);
        var rc = c.R.Recent!; var b = c.R.Budget!; var lim = _c.Limits;
        var anomaly = ((c.Tier >= 1 || c.Level >= 1) && b.UsedUsd >= lim.AnomalyBudgetFraction * b.LimitUsd)
            || (rc.NewDomain && c.T.UrlArgs.Count > 0)
            || (c.Level >= 2 && rc.SendsLastHour >= lim.AnomalySends);
        if (anomaly && KindRank(v.Kind) < KindRank("tap"))
            v = new("tap", "anomaly", "Unusual activity (new domain, many sends or a cost spike). Please confirm to continue.");
        if (v.Kind == "allow")
            return new(PolicyDecision.Allow, v.Rule, v.Reason, null, _c.Version, SnapshotBefore: c.Tier == 1);
        var k = _c.Approvals[v.Kind];
        var spec = new ApprovalSpec(v.Kind, k.Ttl, k.Devices, k.Remaining);
        return new(PolicyDecision.RequireApproval, v.Rule, v.Reason, spec, _c.Version, SnapshotBefore: c.Tier == 1, PausesRun: v.Rule == "anomaly" || anomaly);
    }
}

static class Reasons
{
    public static string For(string kind) => kind switch
    {
        "tap" => "Needs your tap on the card.",
        "tap_voice" => "Has external effects; say confirm or tap the card.",
        "tap_count" => "Bulk delete; tap and say the number of files.",
        "pin" => "Host action; owner PIN on the desktop.",
        "pin_second_device" => "Needs the owner PIN, then a tap on a second device.",
        _ => "Approval needed.",
    };
}
