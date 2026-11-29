using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jarvis.AgentLoop.Grants;

/// <summary>What a grant allows: one tool, with exactly these arguments, for one device, until a deadline, once.</summary>
public sealed record GrantClaims(string GrantId, string ApprovalId, string Tool, string ArgsHash, string DeviceId, DateTimeOffset ExpiresAt);

public enum GrantResult { Valid, Malformed, BadSignature, Expired, WrongTool, WrongArgs, WrongDevice, AlreadyUsed }

/// <summary>Remembers which grants were used. TryConsume is atomic: of two concurrent calls with the same id exactly one returns true.</summary>
public interface IGrantStore
{
    bool TryConsume(string grantId, DateTimeOffset expiresAt, DateTimeOffset now);
}

public sealed class InMemoryGrantStore : IGrantStore
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new();
    public bool TryConsume(string grantId, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        foreach (var old in _used.Where(kv => kv.Value < now).Select(kv => kv.Key)) _used.TryRemove(old, out _); // forget expired ids
        return _used.TryAdd(grantId, expiresAt);
    }
}

/// <summary>
/// Signs and checks grants with ECDSA P-256. The API holds the private key and mints; the runner is given only the public key,
/// so a compromised runner can check grants but can never make one. Token = base64url(payload) + "." + base64url(signature).
/// </summary>
public sealed class GrantSigner
{
    private readonly ECDsa _key;
    private readonly bool _canSign;

    private GrantSigner(ECDsa key, bool canSign) { _key = key; _canSign = canSign; }

    public static GrantSigner Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256), true);
    /// <summary>Verify-only signer built from an exported public key (what the runner receives at pairing).</summary>
    public static GrantSigner FromPublicKey(byte[] subjectPublicKeyInfo)
    {
        var k = ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out _);
        return new GrantSigner(k, false);
    }
    public byte[] ExportPublicKey() => _key.ExportSubjectPublicKeyInfo();

    public string Mint(GrantClaims c)
    {
        if (!_canSign) throw new InvalidOperationException("verify-only signer cannot mint");
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["jti"] = c.GrantId, ["apr"] = c.ApprovalId, ["tool"] = c.Tool, ["args"] = c.ArgsHash, ["dev"] = c.DeviceId, ["exp"] = c.ExpiresAt.ToUnixTimeSeconds(),
        }));
        return B64(payload) + "." + B64(_key.SignData(payload, HashAlgorithmName.SHA256));
    }

    /// <summary>Checks everything, then consumes the grant. Consumption is last, so a grant that fails any check stays unused.</summary>
    public GrantResult Verify(string token, string tool, string argsHash, string deviceId, DateTimeOffset now, IGrantStore store)
    {
        var parts = (token ?? "").Split('.');
        if (parts.Length != 2 || token!.Length > 4096) return GrantResult.Malformed;
        byte[] payload, sig;
        try { payload = UnB64(parts[0]); sig = UnB64(parts[1]); } catch (FormatException) { return GrantResult.Malformed; }
        if (!_key.VerifyData(payload, sig, HashAlgorithmName.SHA256)) return GrantResult.BadSignature;

        string jti, t, a, dev; long exp;
        try
        {
            using var d = JsonDocument.Parse(payload);
            var r = d.RootElement;
            jti = r.GetProperty("jti").GetString()!; t = r.GetProperty("tool").GetString()!; a = r.GetProperty("args").GetString()!;
            dev = r.GetProperty("dev").GetString()!; exp = r.GetProperty("exp").GetInt64();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or NullReferenceException) { return GrantResult.Malformed; }

        var expires = DateTimeOffset.FromUnixTimeSeconds(exp);
        if (now >= expires) return GrantResult.Expired;
        if (!Same(t, tool)) return GrantResult.WrongTool;
        if (!Same(a, argsHash)) return GrantResult.WrongArgs;
        if (!Same(dev, deviceId)) return GrantResult.WrongDevice;
        return store.TryConsume(jti, expires, now) ? GrantResult.Valid : GrantResult.AlreadyUsed;
    }

    private static bool Same(string x, string y) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(x), Encoding.UTF8.GetBytes(y));
    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] UnB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
