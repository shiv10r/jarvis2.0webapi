using System.Security.Cryptography;
using System.Text;

namespace Jarvis.Api.Services;

public sealed record Caller(string UserId, string DisplayName, IReadOnlyList<string> Roles, string DeviceId,
    string DeviceKind, bool Trusted)
{
    public bool IsDemo => Roles.Contains("demo", StringComparer.Ordinal);

    public bool IsOwner => Roles.Contains("owner", StringComparer.Ordinal);

    public IReadOnlyList<string> AllowedModes => IsDemo
        ? ["ask"]
        : DeviceKind == "desktop" ? ["ask", "code", "build", "owner"] : ["ask", "code", "build"];

    /// <summary>
    /// Who is calling. In the mock environment (tests and fixtures) it is permissive. Everywhere else:
    /// the bearer token must equal the configured owner token (or the configured demo token), compared in constant time;
    /// the device kind and trust come ONLY from the configured trusted-device list, never from request headers.
    /// No configured token means nobody can log in.
    /// </summary>
    public static Caller? From(HttpContext ctx, IConfiguration config)
    {
        var environment = config["Jarvis:Environment"] ?? "mock";
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "";
        // A browser WebSocket cannot set headers, so SignalR sends the token as ?access_token=. Accepted on the hub path only.
        if (token.Length == 0 && ctx.Request.Path.StartsWithSegments("/hubs")) token = ctx.Request.Query["access_token"].ToString().Trim();
        var deviceId = ctx.Request.Headers["X-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId) || deviceId.Length > 64) deviceId = environment == "mock" ? "dev_mock" : "dev_unknown";

        if (environment == "mock") return MockCaller(token, deviceId, ctx);

        var ownerToken = config["Jarvis:OwnerToken"] ?? config["JARVIS_OWNER_TOKEN"];
        var demoToken = config["Jarvis:DemoToken"];
        var (kind, trusted) = DeviceFor(deviceId, config["Jarvis:TrustedDevices"], ctx.Request.Headers["X-Device-Secret"].ToString());

        if (Same(token, ownerToken)) return new Caller("usr_owner", "Owner", ["owner"], deviceId, kind, trusted);
        if (Same(token, demoToken)) return new Caller("usr_demo", "Demo", ["demo"], deviceId, "phone", false);
        return null;
    }

    /// <summary>
    /// Trusted devices are configured as "id:kind[:secret];...", for example "laptop1:desktop:s3cret;phone1:phone".
    /// A device with a secret is trusted only when the request sends the same secret (X-Device-Secret), so knowing the id is not enough.
    /// Anything else is an untrusted phone.
    /// </summary>
    public static (string Kind, bool Trusted) DeviceFor(string deviceId, string? trustedList, string? presentedSecret = null)
    {
        foreach (var entry in (trustedList ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':', 3);
            if (parts[0] != deviceId) continue;
            if (parts.Length == 3 && parts[2].Length > 0 && !Same(presentedSecret ?? "", parts[2])) return ("phone", false);
            var kind = parts.Length >= 2 ? parts[1].ToLowerInvariant() : "phone";
            return (kind is "phone" or "desktop" or "tablet" ? kind : "phone", true);
        }
        return ("phone", false);
    }

    private static bool Same(string given, string? expected) =>
        !string.IsNullOrEmpty(given) && !string.IsNullOrEmpty(expected) &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

    private static Caller MockCaller(string token, string deviceId, HttpContext ctx)
    {
        var demo = token.Equals("demo", StringComparison.OrdinalIgnoreCase);
        var kind = ctx.Request.Headers["X-Device-Kind"].ToString().ToLowerInvariant();
        if (kind is not ("phone" or "desktop" or "tablet")) kind = "desktop";
        var trusted = !ctx.Request.Headers["X-Device-Trusted"].ToString().Equals("false", StringComparison.OrdinalIgnoreCase);
        return demo
            ? new Caller("usr_demo", "Demo", ["demo"], deviceId, kind, trusted)
            : new Caller("usr_owner", "Owner", ["owner"], deviceId, kind, trusted);
    }
}
