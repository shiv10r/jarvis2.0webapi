using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Jarvis.Api.Services;

/// <summary>
/// Holds approvals that are waiting for a human. Each has a random nonce; a decision needs the right approval id AND nonce,
/// is accepted exactly once (compare-and-remove), and a wrong nonce changes nothing. An unanswered approval expires as denied.
/// </summary>
public sealed class ApprovalBroker
{
    private sealed record Pending(string RunId, string Nonce, TaskCompletionSource<bool> Tcs);
    private readonly ConcurrentDictionary<string, Pending> _pending = new();

    public (string ApprovalId, string Nonce, Task<bool> Decision) Open(string runId, TimeSpan ttl, CancellationToken ct)
    {
        var id = "apr_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var p = new Pending(runId, nonce, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        _pending[id] = p;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(ttl, ct); } catch (OperationCanceledException) { }
            if (_pending.TryRemove(new KeyValuePair<string, Pending>(id, p))) p.Tcs.TrySetResult(false); // expired or run stopped: denied
        });
        return (id, nonce, p.Tcs.Task);
    }

    /// <summary>True only when this call decided a still-pending approval with the right nonce.</summary>
    public bool Decide(string approvalId, string nonce, bool approve)
    {
        if (!_pending.TryGetValue(approvalId, out var p)) return false;
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(p.Nonce), System.Text.Encoding.UTF8.GetBytes(nonce ?? ""))) return false; // wrong nonce: leave it pending
        if (!_pending.TryRemove(new KeyValuePair<string, Pending>(approvalId, p))) return false; // someone else decided first
        p.Tcs.TrySetResult(approve);
        return true;
    }

    public bool BelongsTo(string approvalId, string runId) => _pending.TryGetValue(approvalId, out var p) && p.RunId == runId;
}
