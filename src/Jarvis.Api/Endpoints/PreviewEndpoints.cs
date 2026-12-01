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

    // sandbox without allow-same-origin and allow-top-navigation: the page gets no access to this server's origin and cannot navigate the owner away. Scripts only from itself and esm.sh.
    private const string Csp = "sandbox allow-scripts allow-forms; default-src 'none'; script-src 'self' 'unsafe-inline' https://esm.sh; " +
        "style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src https://esm.sh; base-uri 'none'; form-action 'none'";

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

            ctx.Response.Headers["Content-Security-Policy"] = Csp;
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*"; // a sandboxed page has an opaque origin, so its own module scripts are fetched cross-origin; these are public read-only files
            return Results.File(File.ReadAllBytes(full), type);
        });
    }
}
