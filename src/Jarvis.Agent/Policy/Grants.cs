using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.Agent.Policy;

public sealed record GrantBinding(string RunId, string CallId, string Tool, string ArgsHash)
{
    public static GrantBinding For(string runId, string callId, string tool, JsonElement args)
        => new(runId, callId, tool, CanonicalJson.Sha256Hex(args));
}

public sealed record GrantPayload(string? Id, string? RunId, string? CallId, string? Tool, string? ArgsHash, string? UserId, long IssuedAt, long ExpiresAt);

/// <summary>One proof step as the API saw it. The API verifies PINs and STT confidence; the engine only judges completeness.</summary>
public sealed record Proof(string Method, string DeviceId, string DeviceKind, bool Trusted,
    double Confidence = 0, bool ConfirmWord = false, int? SpokenCount = null);

/// <summary>Who decided. Only a human user on a trusted device can approve; agents and children never can.</summary>
public sealed record Decider(string Kind, string UserId, bool Trusted);

public sealed record GrantResult(string? Token, string? Error)
{
    public bool Ok => Token != null;
}

public sealed record GrantCheck(bool Ok, string Code, string Reason)
{
    public static GrantCheck Fail(string reason) => new(false, "grant_invalid", reason);
    public static readonly GrantCheck Valid = new(true, "ok", "");
}

public static class ApprovalRules
{
    /// <summary>Proof steps still missing for an approval kind (ApprovalStep enum). Empty list means satisfied.</summary>
    public static IReadOnlyList<string> Remaining(PolicyConfig cfg, string kind, IReadOnlyList<Proof> proofs, int? dryRunCount)
    {
        if (!cfg.Approvals.ContainsKey(kind)) return new[] { "unknown_kind" };
        bool Tap(Proof p) => p.Method == "tap" && p.Trusted;
        bool Voice(Proof p) => p.Method == "voice" && p.Trusted && p.ConfirmWord && p.Confidence >= cfg.Limits.MinVoiceConfidence;
        bool Pin(Proof p) => p.Method == "pin" && p.Trusted && p.DeviceKind == "desktop";
        var missing = new List<string>();
        switch (kind)
        {
            case "tap": if (!proofs.Any(Tap)) missing.Add("tap"); break;
            case "tap_voice": if (!proofs.Any(p => Tap(p) || Voice(p))) missing.Add("confirm"); break;   // voice allowed for T2 only
            case "tap_count":
                if (!proofs.Any(Tap)) missing.Add("tap");
                if (dryRunCount is null || !proofs.Any(p => Tap(p) && p.SpokenCount == dryRunCount)) missing.Add("count");
                break;
            case "pin": if (!proofs.Any(Pin)) missing.Add("pin"); break;
            case "pin_second_device":
                var pin = proofs.FirstOrDefault(Pin);
                if (pin is null) { missing.Add("pin"); missing.Add("second_device"); }
                else if (!proofs.Any(p => Tap(p) && p.DeviceId != pin.DeviceId)) missing.Add("second_device");
                break;
            default: missing.Add("unknown_kind"); break;
        }
        return missing;
    }
}

/// <summary>Held by the API only: holds the ECDSA P-256 private key.</summary>
public sealed class GrantIssuer
{
    readonly ECDsa _key; readonly PolicyConfig _cfg; readonly Func<DateTimeOffset> _now;

    public GrantIssuer(ECDsa privateKey, PolicyConfig cfg, Func<DateTimeOffset>? clock = null)
    {
        GrantVerifier.RequireP256(privateKey);
        _key = privateKey; _cfg = cfg; _now = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public GrantResult Issue(GrantBinding b, string kind, Decider decider, IReadOnlyList<Proof> proofs, int? dryRunCount = null)
    {
        if (decider.Kind != "user" || !decider.Trusted) return new(null, "Only a trusted user can approve; agents and child agents never can.");
        if (!_cfg.Approvals.TryGetValue(kind, out var rule)) return new(null, "Unknown approval kind.");
        var rem = ApprovalRules.Remaining(_cfg, kind, proofs, dryRunCount);
        if (rem.Count > 0) return new(null, "Approval incomplete: " + string.Join(",", rem));
        var now = _now().ToUnixTimeSeconds();
        var payload = new GrantPayload(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            b.RunId, b.CallId, b.Tool, b.ArgsHash, decider.UserId, now, now + rule.Ttl);
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(payload, GrantVerifier.Json));
        var sig = _key.SignData(Encoding.ASCII.GetBytes(body), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new(body + "." + B64(sig), null);
    }

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Held by the runner and connectors: public key only. Tracks used grant ids to refuse replays.</summary>
public sealed class GrantVerifier
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    const int SkewSeconds = 30, MaxLifetimeSeconds = 300;
    readonly ECDsa _pub; readonly PolicyConfig _cfg; readonly Func<DateTimeOffset> _now;
    readonly ConcurrentDictionary<string, long> _used = new();
    readonly object _gate = new();

    public GrantVerifier(ECDsa publicKey, PolicyConfig cfg, Func<DateTimeOffset>? clock = null)
    {
        RequireP256(publicKey);
        _pub = publicKey; _cfg = cfg; _now = clock ?? (() => DateTimeOffset.UtcNow);
    }

    internal static void RequireP256(ECDsa k)
    {
        var p = k.ExportParameters(false);
        if (k.KeySize != 256 || p.Curve.Oid?.Value != "1.2.840.10045.3.1.7") throw new ArgumentException("ECDSA P-256 required");
    }

    public GrantCheck Verify(string? token, string runId, string callId, string tool, JsonElement args)
    {
        try
        {
            if (string.IsNullOrEmpty(token) || token.Length > _cfg.Limits.MaxGrantTokenChars) return GrantCheck.Fail("missing or oversized grant");
            var parts = token.Split('.');
            if (parts.Length != 2) return GrantCheck.Fail("malformed grant");
            var sig = Unb64(parts[1]);
            if (sig is null || sig.Length != 64) return GrantCheck.Fail("malformed signature");
            if (!_pub.VerifyData(Encoding.ASCII.GetBytes(parts[0]), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return GrantCheck.Fail("bad signature");
            var raw = Unb64(parts[0]);
            var g = raw is null ? null : JsonSerializer.Deserialize<GrantPayload>(raw, Json);
            if (g?.Id is null || g.RunId is null || g.CallId is null || g.Tool is null || g.ArgsHash is null) return GrantCheck.Fail("incomplete grant");
            var now = _now().ToUnixTimeSeconds();
            if (g.ExpiresAt <= now) return GrantCheck.Fail("grant expired");
            if (g.IssuedAt > now + SkewSeconds || g.ExpiresAt - g.IssuedAt > MaxLifetimeSeconds || g.ExpiresAt <= g.IssuedAt) return GrantCheck.Fail("implausible lifetime");
            if (!Eq(g.RunId, runId) || !Eq(g.CallId, callId) || !Eq(g.Tool, tool)) return GrantCheck.Fail("grant is for a different call");
            if (!Eq(g.ArgsHash, CanonicalJson.Sha256Hex(args))) return GrantCheck.Fail("arguments changed after approval");
            lock (_gate)
            {
                if (_used.Count > 2000) foreach (var kv in _used.Where(k => k.Value + SkewSeconds < now).ToList()) _used.TryRemove(kv.Key, out _);
                if (!_used.TryAdd(g.Id, g.ExpiresAt)) return GrantCheck.Fail("grant already used");
            }
            return GrantCheck.Valid;
        }
        catch (Exception) { return GrantCheck.Fail("grant could not be verified"); }
    }

    static bool Eq(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    static byte[]? Unb64(string s)
    {
        if (s.Length == 0 || s.Length > 2000) return null;
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(t); } catch (FormatException) { return null; }
    }
}
