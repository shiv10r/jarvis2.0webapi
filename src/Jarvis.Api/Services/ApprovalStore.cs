using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Jarvis.AgentLoop.Grants;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed record ApprovalRecord(string Id, string RunId, string CallId, string StepId, string Nonce, string Kind,
    string Tier, string? Level, string Title, string Spoken, IReadOnlyDictionary<string, object?> Preview,
    DryRun? DryRun, DateTimeOffset ExpiresAt, IReadOnlyList<string> AllowedDevices, IReadOnlyList<string> Remaining,
    string Status);

public sealed record Grant(string Id, string Token, DateTimeOffset ExpiresAt, string RunId, string CallId);

public sealed class ApprovalStore
{
    private sealed class Entry(ApprovalRecord record)
    {
        public object Gate { get; } = new();
        public ApprovalRecord Record = record;
        public string? FirstDeviceId;
        public string? GrantToken;
        public string? GrantDevice;
        public readonly TaskCompletionSource<string> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PinState
    {
        public int Failures;
        public int Locks; // how many times the owner has been locked out since the last correct PIN: each one doubles the next lock
        public DateTimeOffset? LockUntil;
    }

    private readonly ConcurrentDictionary<string, Entry> _items = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PinState> _pinStates = new(StringComparer.Ordinal);
    private readonly object _pinGate = new();
    private readonly Func<DateTimeOffset> _now;
    private readonly byte[]? _pinSalt;
    private readonly byte[]? _pinHash;

    public ApprovalStore(IConfiguration config, Func<DateTimeOffset>? clock = null)
    {
        _now = clock ?? (() => DateTimeOffset.UtcNow);
        var pin = config["Jarvis:OwnerPin"];
        if (!string.IsNullOrEmpty(pin))
        {
            _pinSalt = RandomNumberGenerator.GetBytes(16);
            _pinHash = Hash(pin, _pinSalt);
        }
    }

    private readonly GrantSigner _signer = GrantSigner.Create();
    private readonly IGrantStore _usedGrants = new InMemoryGrantStore();
    private int _grantCount;

    public int GrantCount => Volatile.Read(ref _grantCount);

    public ApprovalRecord Seed(string kind, string nonce, string? runId = null, int? dryRunCount = null,
        DateTimeOffset? expiresAt = null)
    {
        var record = new ApprovalRecord(Ids.New("apr"), runId ?? Ids.NewRun(), Ids.New("tc"), Ids.New("stp"),
            nonce, kind, kind.StartsWith("pin", StringComparison.Ordinal) ? "T3" : "T2", null,
            "Confirm " + kind, "Confirm", new Dictionary<string, object?> { ["kind"] = kind },
            dryRunCount is null ? null : new DryRun(dryRunCount.Value, [], false, "snapshot"),
            expiresAt ?? _now().AddMinutes(2), ["any_trusted"], [], "pending");
        _items[record.Id] = new Entry(record);
        return record;
    }

    /// <summary>Opens a real approval for an agent action (random nonce, tap kind, expires after ttl). The decision arrives through the secured REST route.</summary>
    public ApprovalRecord Create(string runId, string callId, string tier, string title, string spoken, IReadOnlyDictionary<string, object?> preview, TimeSpan ttl, string kind = "tap")
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var record = new ApprovalRecord(Ids.New("apr"), runId, callId, callId, nonce, kind, tier, null, title, spoken, preview, null,
            _now() + ttl, ["any_trusted"], [], "pending");
        _items[record.Id] = new Entry(record);
        return record;
    }

    /// <summary>Completes with the final status (approved, denied, expired or cancelled). An approval nobody answers in time becomes expired.</summary>
    public async Task<string> WaitAsync(string id, CancellationToken ct)
    {
        if (!_items.TryGetValue(id, out var e)) return "cancelled";
        var ttl = e.Record.ExpiresAt - _now();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ttl > TimeSpan.Zero ? ttl : TimeSpan.Zero);
        try { return await e.Done.Task.WaitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            var reason = ct.IsCancellationRequested ? "cancelled" : "expired";
            // A decision may be in flight ("deciding") and later released (wrong nonce). Keep trying to end the approval; never wait forever.
            var deadline = _now().AddSeconds(5);
            while (!e.Done.Task.IsCompleted)
            {
                if (TryBeginDecision(id)) { FinishDecision(id, reason); break; }
                if (_now() >= deadline)
                {
                    lock (e.Gate) e.Record = e.Record with { Status = reason };
                    e.Done.TrySetResult(reason);
                    break;
                }
                await Task.Delay(25, CancellationToken.None);
            }
            return await e.Done.Task;
        }
    }

    public ApprovalRecord? Get(string id) => Snapshot(id);

    public ApprovalView? View(string id) =>
        Get(id) is { } r ? ToView(r.Status == "deciding" ? r with { Status = "pending" } : r) : null;

    public IReadOnlyList<ApprovalView> List(string? status)
    {
        var now = _now();
        foreach (var e in _items.Values)
        {
            lock (e.Gate)
            {
                if (e.Record.Status == "pending" && e.Record.ExpiresAt <= now)
                    e.Record = e.Record with { Status = "expired" };
            }
        }

        return _items.Values
            .Select(e => Snapshot(e))
            .Where(r => r is not null && r.Status != "deciding" && (status is null || r.Status == status))
            .OrderByDescending(r => r!.ExpiresAt)
            .Select(r => ToView(r!))
            .ToList();
    }

    public bool TryBeginDecision(string id)
    {
        if (!_items.TryGetValue(id, out var e)) return false;
        lock (e.Gate)
        {
            if (e.Record.Status != "pending") return false;
            e.Record = e.Record with { Status = "deciding" };
            return true;
        }
    }

    public void FinishDecision(string id, string status)
    {
        if (!_items.TryGetValue(id, out var e)) return;
        lock (e.Gate)
        {
            if (e.Record.Status != "deciding") return;
            e.Record = e.Record with { Status = status };
            if (status is not ("pending" or "deciding")) e.Done.TrySetResult(status);
        }
    }

    public void ReleaseDecision(string id) => FinishDecision(id, "pending");

    public bool IsExpired(string id)
    {
        if (!_items.TryGetValue(id, out var e)) return false;
        lock (e.Gate) return e.Record.ExpiresAt <= _now();
    }

    public bool IsExpiredStatus(string id)
    {
        if (!_items.TryGetValue(id, out var e)) return false;
        lock (e.Gate) return e.Record.Status == "expired" ||
                               e.Record.Status == "deciding" && e.Record.ExpiresAt <= _now();
    }

    public void SetFirstDevice(string id, string deviceId)
    {
        if (!_items.TryGetValue(id, out var e)) return;
        lock (e.Gate)
        {
            e.FirstDeviceId = deviceId;
            e.Record = e.Record with { Remaining = ["second_device"] };
        }
    }

    public string? FirstDevice(string id)
    {
        if (!_items.TryGetValue(id, out var e)) return null;
        lock (e.Gate) return e.FirstDeviceId;
    }

    public bool VerifyPin(string? pin) =>
        _pinHash is not null && _pinSalt is not null && pin is not null &&
        CryptographicOperations.FixedTimeEquals(Hash(pin, _pinSalt), _pinHash);

    public void ClearPinFailures(string ownerId, string deviceId)
    {
        lock (_pinGate) _pinStates.TryRemove(PinKey(ownerId, deviceId), out _);
    }

    public bool PinLocked(string ownerId, string deviceId, out int retryAfter)
    {
        retryAfter = 0;
        var key = PinKey(ownerId, deviceId);
        lock (_pinGate)
        {
            if (!_pinStates.TryGetValue(key, out var state) || state.LockUntil is not { } until) return false;
            var left = until - _now();
            if (left <= TimeSpan.Zero)
            {
                state.LockUntil = null; // the lock ended, but the lockout history stays: only a correct PIN resets it
                state.Failures = 0;
                return false;
            }

            retryAfter = (int)Math.Ceiling(left.TotalSeconds);
            return true;
        }
    }

    public int RecordPinFailure(string ownerId, string deviceId)
    {
        var key = PinKey(ownerId, deviceId);
        lock (_pinGate)
        {
            var state = _pinStates.GetOrAdd(key, _ => new PinState());
            state.Failures++;
            if (state.Failures >= 3)
            {
                state.Locks++;
                // 15 minutes, then 30, 60, ... up to a day: guessing a PIN gets slower every time, not a fresh 3 tries every 15 minutes.
                state.LockUntil = _now().AddMinutes(Math.Min(24 * 60, 15 * Math.Pow(2, Math.Min(state.Locks - 1, 7))));
            }
            return state.Failures;
        }
    }

    /// <summary>Mints an ECDSA-signed, single-use grant bound to this approval's tool, exact arguments and the deciding device.</summary>
    public Grant MintGrant(ApprovalRecord record, string deviceId = "dev_unknown")
    {
        Interlocked.Increment(ref _grantCount);
        var id = Ids.New("grt");
        var expires = _now().AddMinutes(5);
        var token = _signer.Mint(new GrantClaims(id, record.Id, ToolOf(record), ArgsHashOf(ArgsOf(record)), deviceId, expires));
        if (_items.TryGetValue(record.Id, out var e)) lock (e.Gate) { e.GrantToken = token; e.GrantDevice = deviceId; }
        return new Grant(id, token, expires, record.RunId, record.CallId);
    }

    /// <summary>
    /// Checks the grant minted for this approval against the tool and arguments about to run, then consumes it (a grant works once).
    /// What this proves: the signature is ours, the grant is unexpired and unused, and the tool and exact arguments match what was approved.
    /// The device recorded in the grant is the device that APPROVED; the check compares it with itself, so it is an audit field here, not a
    /// second check. Binding a grant to the device that will RUN the action belongs with the runner (which verifies with the public key only).
    /// </summary>
    public bool VerifyGrant(string approvalId, string tool, string argsJson)
    {
        if (!_items.TryGetValue(approvalId, out var e)) return false;
        string? token, device;
        lock (e.Gate) { token = e.GrantToken; device = e.GrantDevice; }
        if (token is null || device is null) return false;
        return _signer.Verify(token, tool, ArgsHashOf(argsJson), device, _now(), _usedGrants) == GrantResult.Valid;
    }

    private static string ToolOf(ApprovalRecord r) => r.Preview.TryGetValue("tool", out var t) ? t?.ToString() ?? "" : "";

    private static string ArgsOf(ApprovalRecord r) => r.Preview.TryGetValue("args", out var a) ? a?.ToString() ?? "{}" : "{}";

    private static string ArgsHashOf(string argsJson)
    {
        try { using var d = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson); return ArgsHash.Of(d.RootElement); }
        catch (JsonException) { return "invalid"; }
    }

    private ApprovalRecord? Snapshot(Entry entry)
    {
        lock (entry.Gate) return entry.Record;
    }

    private ApprovalRecord? Snapshot(string id) => _items.TryGetValue(id, out var e) ? Snapshot(e) : null;

    // The lockout is per owner. A device id is chosen by the client, so keying on it would let an attacker rotate ids to reset the counter.
    private static string PinKey(string ownerId, string deviceId) => ownerId;

    private static byte[] Hash(string value, byte[] salt)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var input = new byte[salt.Length + bytes.Length];
        Buffer.BlockCopy(salt, 0, input, 0, salt.Length);
        Buffer.BlockCopy(bytes, 0, input, salt.Length, bytes.Length);
        return SHA256.HashData(input);
    }

    private static ApprovalView ToView(ApprovalRecord r) =>
        new(r.Id, r.RunId, r.CallId, r.StepId, r.Nonce, r.Kind, r.Tier, r.Level, r.Title, r.Spoken, r.Preview,
            r.DryRun, r.ExpiresAt, r.AllowedDevices, r.Remaining, r.Status);
}
