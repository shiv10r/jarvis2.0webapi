using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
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
        public ApprovalRecord Record = record;
        public int PinFailures;
        public DateTimeOffset? PinLockUntil;
        public string? FirstDeviceId;
    }

    private readonly ConcurrentDictionary<string, Entry> _items = new(StringComparer.Ordinal);
    private readonly string? _pinHash;

    public ApprovalStore(IConfiguration config)
    {
        var pin = config["Jarvis:OwnerPin"];
        _pinHash = string.IsNullOrEmpty(pin) ? null : Hash(pin);
    }

    public ApprovalRecord Seed(string kind, string nonce, string? runId = null, int? dryRunCount = null,
        DateTimeOffset? expiresAt = null)
    {
        var record = new ApprovalRecord(Ids.New("apr"), runId ?? Ids.NewRun(), Ids.New("tc"), Ids.New("stp"),
            nonce, kind, kind.StartsWith("pin", StringComparison.Ordinal) ? "T3" : "T2", null,
            "Confirm " + kind, "Confirm", new Dictionary<string, object?> { ["kind"] = kind },
            dryRunCount is null ? null : new DryRun(dryRunCount.Value, [], false, "snapshot"),
            expiresAt ?? DateTimeOffset.UtcNow.AddMinutes(2), ["any_trusted"], [], "pending");
        _items[record.Id] = new Entry(record);
        return record;
    }

    public ApprovalRecord? Get(string id) => _items.TryGetValue(id, out var e) ? e.Record : null;

    public ApprovalView? View(string id) => Get(id) is { } r ? ToView(r) : null;

    public IReadOnlyList<ApprovalView> List(string? status)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var e in _items.Values)
        {
            if (e.Record.Status == "pending" && e.Record.ExpiresAt <= now) e.Record = e.Record with { Status = "expired" };
        }

        return _items.Values.Select(e => e.Record)
            .Where(r => status is null || r.Status == status)
            .OrderByDescending(r => r.ExpiresAt)
            .Select(ToView).ToList();
    }

    public void SetStatus(string id, string status)
    {
        if (_items.TryGetValue(id, out var e)) e.Record = e.Record with { Status = status };
    }

    public void SetFirstDevice(string id, string deviceId)
    {
        if (!_items.TryGetValue(id, out var e)) return;
        e.FirstDeviceId = deviceId;
        e.Record = e.Record with { Remaining = ["second_device"] };
    }

    public string? FirstDevice(string id) => _items.TryGetValue(id, out var e) ? e.FirstDeviceId : null;

    public bool VerifyPin(string? pin) =>
        _pinHash is not null && pin is not null &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(pin)),
            Convert.FromHexString(_pinHash));

    public bool PinLocked(string id, out int retryAfter)
    {
        retryAfter = 0;
        if (!_items.TryGetValue(id, out var e) || e.PinLockUntil is not { } until) return false;
        var left = until - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero) { e.PinLockUntil = null; e.PinFailures = 0; return false; }
        retryAfter = (int)Math.Ceiling(left.TotalSeconds);
        return true;
    }

    public int RecordPinFailure(string id)
    {
        if (!_items.TryGetValue(id, out var e)) return 0;
        e.PinFailures++;
        if (e.PinFailures >= 3) e.PinLockUntil = DateTimeOffset.UtcNow.AddMinutes(15);
        return e.PinFailures;
    }

    public Grant MintGrant(ApprovalRecord record) =>
        new(Ids.New("grt"), Secrets.Token("grt"), DateTimeOffset.UtcNow.AddMinutes(5), record.RunId, record.CallId);

    private static ApprovalView ToView(ApprovalRecord r) =>
        new(r.Id, r.RunId, r.CallId, r.StepId, r.Nonce, r.Kind, r.Tier, r.Level, r.Title, r.Spoken, r.Preview,
            r.DryRun, r.ExpiresAt, r.AllowedDevices, r.Remaining, r.Status);

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
