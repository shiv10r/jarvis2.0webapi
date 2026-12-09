using System.Diagnostics;

namespace Jarvis.Api.Services;

/// <summary>Response headers for a JSON API, and a request log line that never contains a secret.</summary>
public static class HttpHardening
{
    /// <summary>
    /// The API only returns JSON, so the browser is told not to sniff, frame, cache or run anything from it.
    /// HSTS is sent only on a secure request (Render and Vercel terminate TLS and set X-Forwarded-Proto).
    /// </summary>
    public static void UseSecurityHeaders(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                var h = ctx.Response.Headers;
                h["X-Content-Type-Options"] = "nosniff";
                if (!ctx.Request.Path.StartsWithSegments("/preview")) h["X-Frame-Options"] = "DENY"; // the preview page is framed by the web app (its own CSP names who may)
                h["Referrer-Policy"] = "no-referrer";
                // The preview page (what Jarvis built) sets its own, looser policy on purpose; every other route keeps the strict one.
                if (!ctx.Request.Path.StartsWithSegments("/preview")) h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
                h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store"; // runs and approvals are never cached
                var secure = ctx.Request.IsHttps || string.Equals(ctx.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);
                if (secure) h["Strict-Transport-Security"] = "max-age=31536000";
                return Task.CompletedTask;
            });
            await next();
        });
    }

    /// <summary>
    /// Local mode accepts requests without a login, so it must only answer requests ADDRESSED to this computer. Otherwise a website can point
    /// its own name at 127.0.0.1 (DNS rebinding) and talk to the API as if it were the same site. Outside local mode every request needs a token.
    /// Jarvis:AllowedHosts (comma separated) adds names, for example this computer's address on the home network.
    /// </summary>
    public static void UseLocalHostOnly(this WebApplication app)
    {
        var config = app.Services.GetRequiredService<IConfiguration>();
        if ((config["Jarvis:Environment"] ?? "mock") != "mock") return;
        var allowed = new HashSet<string>(["localhost", "127.0.0.1", "[::1]", "::1"], StringComparer.OrdinalIgnoreCase);
        foreach (var extra in (config["Jarvis:AllowedHosts"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) allowed.Add(extra);
        app.Use(async (ctx, next) =>
        {
            if (allowed.Contains(ctx.Request.Host.Host)) { await next(); return; }
            ctx.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
        });
    }

    /// <summary>
    /// One line per request: method, path, status, milliseconds. The query string is never logged (the live-stream connection carries
    /// the login token in it), and neither are headers or bodies.
    /// </summary>
    public static void UseRequestLog(this WebApplication app)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Jarvis.Request");
        app.Use(async (ctx, next) =>
        {
            var watch = Stopwatch.StartNew();
            try { await next(); }
            finally
            {
                if (ctx.Request.Path != "/health") // health checks are noise
                    log.LogInformation("{Method} {Path} -> {Status} in {Ms} ms", ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode, watch.ElapsedMilliseconds);
            }
        });
    }
}
