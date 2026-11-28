namespace Jarvis.Api.Services;

public sealed record Caller(string UserId, string DisplayName, IReadOnlyList<string> Roles, string DeviceId,
    string DeviceKind, bool Trusted)
{
    public bool IsDemo => Roles.Contains("demo", StringComparer.Ordinal);

    public bool IsOwner => Roles.Contains("owner", StringComparer.Ordinal);

    public IReadOnlyList<string> AllowedModes => IsDemo
        ? ["ask"]
        : DeviceKind == "desktop" ? ["ask", "code", "build", "owner"] : ["ask", "code", "build"];

    public static Caller? From(HttpContext ctx, IConfiguration config)
    {
        var environment = config["Jarvis:Environment"] ?? "mock";
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "";
        var demo = token.Equals("demo", StringComparison.OrdinalIgnoreCase);
        if (environment != "mock" && token.Length == 0) return null;
        if (environment != "mock" && !demo && !token.StartsWith("owner", StringComparison.OrdinalIgnoreCase)) return null;

        var deviceId = ctx.Request.Headers["X-Device-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId)) deviceId = "dev_mock";
        var kind = ctx.Request.Headers["X-Device-Kind"].ToString().ToLowerInvariant();
        if (kind is not ("phone" or "desktop" or "tablet")) kind = "desktop";
        var trustedHeader = ctx.Request.Headers["X-Device-Trusted"].ToString();
        var trusted = !trustedHeader.Equals("false", StringComparison.OrdinalIgnoreCase);

        return demo
            ? new Caller("usr_demo", "Demo", ["demo"], deviceId, kind, trusted)
            : new Caller("usr_owner", "Owner", ["owner"], deviceId, kind, trusted);
    }
}
