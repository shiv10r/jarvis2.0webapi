using Jarvis.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Jarvis.Api.Tests;

/// <summary>Real caller identity (security review D-038): tokens and device trust are checked, never taken from request headers.</summary>
internal static class CallerTests
{
    private const string Owner = "owner-token-9f3a7c1e";

    private static Caller? Call(Dictionary<string, string?> cfg, string? token, string? deviceId = null, string? kindHeader = null, string? trustedHeader = null, string? secret = null)
    {
        var ctx = new DefaultHttpContext();
        if (token is not null) ctx.Request.Headers.Authorization = "Bearer " + token;
        if (deviceId is not null) ctx.Request.Headers["X-Device-Id"] = deviceId;
        if (kindHeader is not null) ctx.Request.Headers["X-Device-Kind"] = kindHeader;
        if (trustedHeader is not null) ctx.Request.Headers["X-Device-Trusted"] = trustedHeader;
        if (secret is not null) ctx.Request.Headers["X-Device-Secret"] = secret;
        return Caller.From(ctx, new ConfigurationBuilder().AddInMemoryCollection(cfg).Build());
    }

    public static Task Run()
    {
        var live = new Dictionary<string, string?> { ["Jarvis:Environment"] = "production", ["Jarvis:OwnerToken"] = Owner, ["Jarvis:TrustedDevices"] = "laptop1:desktop;phone1:phone" };

        Check.True(Call(live, Owner, "laptop1") is { IsOwner: true }, "the configured owner token is the owner");
        Check.True(Call(live, "ownerX") is null, "a token that merely starts with 'owner' is rejected");
        Check.True(Call(live, Owner + "x") is null, "a near-miss token is rejected");
        Check.True(Call(live, "") is null && Call(live, null) is null, "no token is rejected");
        Check.True(Call(new() { ["Jarvis:Environment"] = "production" }, "anything") is null, "no configured owner token means nobody can log in");
        Check.True(Call(new() { ["Jarvis:Environment"] = "production", ["Jarvis:OwnerToken"] = "" }, "") is null, "an empty configured token never matches an empty header");

        var known = Call(live, Owner, "laptop1")!;
        Check.True(known is { Trusted: true, DeviceKind: "desktop" }, "a configured device is trusted with its configured kind");
        var unknown = Call(live, Owner, "stranger", kindHeader: "desktop", trustedHeader: "true")!;
        Check.True(unknown is { Trusted: false, DeviceKind: "phone" }, "headers cannot make an unknown device trusted or a desktop");
        var spoof = Call(live, Owner, "phone1", kindHeader: "desktop")!;
        Check.True(spoof.DeviceKind == "phone" && !spoof.AllowedModes.Contains("owner"), "a phone cannot claim to be a desktop to reach owner mode");
        Check.True(Call(live, Owner, null)!.Trusted == false, "no device id means untrusted");

        var secured = new Dictionary<string, string?>(live) { ["Jarvis:TrustedDevices"] = "laptop1:desktop:s3cret-abc;phone1:phone" };
        Check.True(Call(secured, Owner, "laptop1") is { Trusted: false, DeviceKind: "phone" }, "a device with a secret is untrusted without it");
        Check.True(Call(secured, Owner, "laptop1", secret: "wrong") is { Trusted: false }, "a wrong device secret is untrusted");
        Check.True(Call(secured, Owner, "laptop1", secret: "s3cret-abc") is { Trusted: true, DeviceKind: "desktop" }, "the right device secret is trusted as desktop");

        var withDemo = new Dictionary<string, string?>(live) { ["Jarvis:DemoToken"] = "demo-public" };
        Check.True(Call(withDemo, "demo-public") is { IsDemo: true, Trusted: false }, "the demo token is demo, never trusted");
        Check.True(Call(live, "demo") is null, "demo is off unless a demo token is configured");

        Check.True(Call(new() { ["Jarvis:Environment"] = "mock" }, "anything") is { IsOwner: true }, "mock environment stays permissive for tests");
        return Task.CompletedTask;
    }
}
