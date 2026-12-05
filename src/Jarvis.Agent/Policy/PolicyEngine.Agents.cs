using System.Text.Json;

namespace Jarvis.Agent.Policy;

/// <summary>Caps for the two tools that hand work onwards: agent.spawn and plan.create.</summary>
public sealed partial class PolicyEngine
{
    PolicyDecision? CheckSpawn(Ctx c)
    {
        if (c.R.Agent!.Depth >= _c.Limits.MaxAgentDepth) return Deny("cap.depth", "Agents cannot nest any deeper.");
        if (c.R.Recent!.RunningChildren >= _c.Limits.MaxRunningChildren) return Deny("cap.children", "Too many child agents are running.");
        var left = Left(c.R.Budget!);
        if (c.Args.TryGetProperty("budgetUsd", out var b) && b.GetDouble() > left + MoneyTolerance) return Deny("budget.share", "Child budget exceeds what is left.");
        foreach (var n in Strings(c.Args, "tools"))
        {
            if (!_c.Tools.TryGetValue(n, out var t)) return Deny("schema.invalid", "Child asked for an unknown tool.");
            if (Ranks.Tier(t.Tier) > c.CapT || Ranks.Level(t.CapLevel ?? t.Level) > c.CapL) return Deny("cap.parent", "Child tools exceed the parent cap.");
        }
        return null;
    }

    // Each step must state a tier/level pair the registry allows; the model can neither lower it nor hide an approval.
    PolicyDecision? CheckPlan(Ctx c, bool demo)
    {
        foreach (var step in c.Args.GetProperty("steps").EnumerateArray())
        {
            if (!_c.Tools.TryGetValue(step.GetProperty("tool").GetString()!, out var t)) return Deny("schema.invalid", "Plan names an unknown tool.");
            var tier = step.GetProperty("tier").GetString()!;
            var level = step.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.String ? lv.GetString() : null;
            var pairs = t.Escalate.Values.Select(e => (e.Tier ?? t.Tier, e.Level ?? t.Level)).Append((t.Tier, t.Level));
            if (!pairs.Contains((tier, level))) return Deny("schema.invalid", "Plan step tier or level does not match the registry.");
            var gated = Ranks.Tier(tier) >= 2 || t.Destructive || (!t.Handoff && Ranks.Level(level) >= 2);
            if (gated && step.GetProperty("needsApproval").ValueKind != JsonValueKind.True) return Deny("schema.invalid", "Plan hides an approval.");
            if (demo && !t.Mock) return Deny("cap.demo", "Demo plans may only use mock tools.");
            if (Ranks.Tier(tier) > c.CapT || Ranks.Level(t.CapLevel ?? level) > c.CapL) return Deny("cap.mode", "Plan step is above the mode cap.");
        }
        return null;
    }

    // Part of step 8: a plan may not give itself more steps or money than the run has.
    PolicyDecision? CheckPlanLimits(Ctx c)
    {
        var b = c.R.Budget!;
        var limits = c.Args.GetProperty("limits");
        if (limits.GetProperty("maxSteps").GetInt64() > b.MaxSteps || c.Args.GetProperty("steps").GetArrayLength() > b.MaxSteps)
            return Deny("budget.steps", "The plan needs more steps than the run allows.");
        var open = b.LimitUsd - b.ReservedUsd!.Value;   // money held for children cannot be planned again
        return limits.GetProperty("budgetUsd").GetDouble() > open + MoneyTolerance ? Deny("budget.cost", "The plan's budget is above the run's limit.") : null;
    }
}
