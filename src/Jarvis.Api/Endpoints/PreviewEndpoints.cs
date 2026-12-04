using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Endpoints;

/// <summary>
/// GET /preview/{path}: shows what Jarvis built. Serves plain static files from the workspace (the same path jail as every tool: no "..", no secret files, no links),
/// GET only, a small set of web file types, 2 MB at most. A built page may load React from a few public CDNs but may NOT call the API or any other server
/// (connect-src), so a generated app can only use the browser. LOCAL ONLY for now: outside the mock environment it answers 404 until previews have a proper sign-in.
/// </summary>
public static class PreviewEndpoints
{
    private const long MaxBytes = 2 * 1024 * 1024;

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".json"] = "application/json", [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp", [".ico"] = "image/x-icon", [".txt"] = "text/plain; charset=utf-8",
    };

    // A built app must be able to keep its data in the browser (localStorage), which needs allow-same-origin; a sandbox without it made every app crash on load (found by the owner, 2026-12-02).
    // What still holds: scripts only from this server and esm.sh, connect-src limited to esm.sh (so the page cannot call this API or any other server), no external images, forms cannot submit, no popups, no top navigation.
    private const string Csp = "sandbox allow-scripts allow-same-origin; default-src 'none'; script-src 'self' 'unsafe-inline' https://esm.sh; " +
        "style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src https://esm.sh; base-uri 'none'; form-action 'none'";

    /// <summary>Who may show a built page in a frame: only the web app's own origins (Jarvis:AllowedOrigins, or the local dev ones).</summary>
    private static string FrameAncestors(IConfiguration config) => "frame-ancestors " + string.Join(' ', JarvisApp.AllowedOrigins(config));

    public static void MapPreviewEndpoints(this WebApplication app)
    {
        app.MapGet("/preview/{**path}", (HttpContext ctx, string? path, Workspace ws, IConfiguration config) =>
        {
            if ((config["Jarvis:Environment"] ?? "mock") != "mock") return Results.NotFound();
            var rel = string.IsNullOrEmpty(path) ? "index.html" : path;
            if (rel.EndsWith('/')) rel += "index.html";
            var full = ws.Resolve(rel, out _);
            if (full is null || !File.Exists(full)) return Results.NotFound();
            if (!Types.TryGetValue(Path.GetExtension(full), out var type)) return Results.NotFound();
            var info = new FileInfo(full);
            if (info.Length > MaxBytes) return Results.StatusCode(413);

            ctx.Response.Headers["Content-Security-Policy"] = Csp + "; " + FrameAncestors(config);
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            // This route has no sign-in, so no other website may read or embed what it serves. The built page itself keeps this origin
            // (allow-same-origin), so its own scripts and styles load without any cross-origin permission.
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Results.File(File.ReadAllBytes(full), type);
        });
    }
}
