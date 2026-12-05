using System.Text.Json;

namespace Jarvis.Agent.Policy;

/// <summary>
/// Deterministic policy engine. No model call, no I/O, no clock. Default deny; any exception denies.
/// Order follows docs/contracts/approvals-policy.md (steps 1-11); the step numbers are in comments.
/// </summary>
public sealed partial class PolicyEngine
{
    readonly PolicyConfig _c;
    public PolicyEngine(PolicyConfig config) { _c = config; }
    public PolicyConfig Config => _c;

    sealed class Ctx
    {
        public required PolicyRequest R;
        public required ToolDef T;
        public required string Name;
        public JsonElement Args;
        public int Tier, Level, CapLevel;
        public bool Destructive;
        public string Mode = "", Role = "";
        public int CapT = 3, CapL = 3;
        public bool Tainted => R.Origin!.TaintedBy is { Count: > 0 };
    }

    public PolicyDecision Evaluate(PolicyRequest? request)
    {
        try { return EvaluateCore(request); }
        catch (Exception) { return Deny("default", "The request could not be evaluated safely."); }
    }

    PolicyDecision EvaluateCore(PolicyRequest? request)
    {
        // 1. Schema (shape, tool known, args valid, claimed tier not lower than the registry's).
        var shape = CheckShape(request);
        if (shape != null) return shape;
        var r = request!;
        var name = r.Tool!.Name!;
        if (!_c.Tools.TryGetValue(name, out var tool)) return Deny("schema.invalid", "Unknown tool.");
        if (r.Args.GetRawText().Length > _c.Limits.MaxArgsChars) return Deny("schema.invalid", "Arguments are too large.");
        var err = ArgSpec.Validate(tool.Schema!, r.Args);
        if (err != null) return Deny("schema.invalid", "Arguments rejected: " + err + ".");
        var ctx = new Ctx { R = r, T = tool, Name = name, Args = r.Args, Mode = r.Mode! };
        ComputeEffective(ctx);
        var claim = CheckClaims(ctx);
        if (claim != null) return claim;

        var d = CheckBlocked(ctx);                       // 2. blocked list
        if (d != null) return d;
        d = CheckSelfModify(ctx);                        // 3. self-modification
        if (d != null) return d;
        d = CheckCaps(ctx);                              // 4. mode / device cap, 5. demo
        if (d != null) return d;
        d = CheckJail(ctx);                              // 6. path and domain jail
        if (d != null) return d;
        d = CheckTaint(ctx);                             // 7. taint
        if (d != null) return d;
        var table = RuleTable(ctx);                      // 10 computed early so 8/9 can use it
        d = CheckBudgetsAndRates(ctx, table);            // 8. budgets and rates
        if (d != null) return d;
        return ApplyAnomalyAndFinish(ctx, table);        // 9. anomaly, then 10/11
    }

    PolicyDecision? CheckShape(PolicyRequest? r)
    {
        if (r is null) return Deny("schema.invalid", "Missing request.");
        if (string.IsNullOrWhiteSpace(r.RunId) || string.IsNullOrWhiteSpace(r.CallId) || string.IsNullOrWhiteSpace(r.UserId)
            || r.Device is null || r.Mode is null || r.Tool?.Name is null || r.Origin is null || r.Agent is null
            || r.Budget is null || r.Recent is null || r.Args.ValueKind != JsonValueKind.Object)
            return Deny("schema.invalid", "Incomplete request.");
        var b = r.Budget;
        if (b.ReservedUsd is not { } held || !IsMoney(b.UsedUsd) || !IsMoney(b.LimitUsd) || !IsMoney(held) || b.Steps < 0 || b.MaxSteps < 0)
            return Deny("schema.invalid", "Invalid budget.");
        if (r.Recent.DeletesLast5m < 0 || r.Recent.SendsLastHour < 0 || r.Recent.LiveGrants < 0 || r.Recent.RunningChildren < 0 || r.Agent.Depth < 0)
            return Deny("schema.invalid", "Invalid counters.");
        return null;
    }

    // Money helpers: reserved money counts as spent. The tolerance absorbs binary rounding (0.3 - 0.1 - 0.2).
    const double MoneyTolerance = 1e-9;
    static bool IsMoney(double v) => double.IsFinite(v) && v >= 0;
    static double Committed(BudgetInfo b) => b.UsedUsd + b.ReservedUsd!.Value;
    static double Left(BudgetInfo b) => b.LimitUsd - Committed(b);

    void ComputeEffective(Ctx c)
    {
        var t = c.T;
        c.Tier = Ranks.Tier(t.Tier);
        c.Level = Ranks.Level(t.Level);
        c.Destructive = t.Destructive;
        foreach (var (arg, esc) in t.Escalate)
            if (c.Args.TryGetProperty(arg, out var v) && v.ValueKind == JsonValueKind.True)
            {
                if (esc.Tier != null) c.Tier = Math.Max(c.Tier, Ranks.Tier(esc.Tier));
                if (esc.Level != null) c.Level = Math.Max(c.Level, Ranks.Level(esc.Level));
            }
        // A two-phase tool (dryRun defaults to true) is a read until the call explicitly sets dryRun=false.
        if (t.Destructive && t.Args.ContainsKey("dryRun"))
        {
            var live = c.Args.TryGetProperty("dryRun", out var dr) && dr.ValueKind == JsonValueKind.False;
            if (!live) { c.Destructive = false; c.Tier = 0; }
        }
        c.CapLevel = t.CapLevel != null ? Ranks.Level(t.CapLevel) : c.Level;
        if (t.Handoff) c.Level = c.CapLevel;   // A3 handoff executes nothing; it is rated by its cap level
    }

    // The registry is the source of truth. A request that claims a lower tier/level or a non-destructive
    // call for a destructive tool is tampered with, so it is denied.
    PolicyDecision? CheckClaims(Ctx c)
    {
        var t = c.R.Tool!;
        try
        {
            if (t.Tier != null && Ranks.Tier(t.Tier) < c.Tier) return Deny("schema.invalid", "Claimed tier is below the registry tier.");
            if (t.Level != null && Ranks.Level(t.Level) < c.Level) return Deny("schema.invalid", "Claimed level is below the registry level.");
        }
        catch (InvalidDataException) { return Deny("schema.invalid", "Unknown tier or level."); }
        if (c.Destructive && !t.Destructive) return Deny("schema.invalid", "Destructive call claimed as safe.");
        // Two-phase tools: the real call must repeat the dry-run count.
        if (c.Destructive && c.T.Args.ContainsKey("confirmCount")
            && !(c.Args.TryGetProperty("confirmCount", out var n) && n.TryGetInt64(out var count) && count >= Strings(c.Args, "paths").Count()))
            return Deny("schema.invalid", "Run the dry run first and send its count.");
        return null;
    }

    PolicyDecision Deny(string rule, string reason) => new(PolicyDecision.Deny, rule, reason, null, _c.Version);
}
