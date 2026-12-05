using System.Collections.Concurrent;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Remembers what a test run's or a commit's files looked like when the person was shown the plan, and lets the call start only if they still look the same.
/// Keyed by the exact argument text of the call (the same text the signed grant is bound to). One use per approval: a second run needs a new plan and a new approval.
/// </summary>
public sealed class PlanGuard
{
    private readonly ConcurrentDictionary<string, string> _expected = new(StringComparer.Ordinal);

    /// <summary>Called when the approval is requested, with the hash of the plan the person is about to see.</summary>
    public void Record(string argsJson, string planHash) => _expected[argsJson] = planHash;

    /// <summary>True only if a plan was recorded for these arguments and it equals the current one. The record is consumed either way.</summary>
    public bool Matches(string argsJson, string currentHash) => _expected.TryRemove(argsJson, out var h) && h == currentHash;
}
