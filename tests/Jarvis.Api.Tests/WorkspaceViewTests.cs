using System.Text.Json;
using Jarvis.Api;

namespace Jarvis.Api.Tests;

/// <summary>The project view's read-only window: a file tree and single files through the same path jail as Jarvis's tools; and only the web app may frame a built page.</summary>
internal static class WorkspaceViewTests
{
    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS project-view: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL project-view: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var root = Path.Combine(Path.GetTempPath(), "jarvis-pv-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "app"));
        Directory.CreateDirectory(Path.Combine(root, "node_modules", "x"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, "index.html"), "<h1>Hi</h1>");
        File.WriteAllText(Path.Combine(root, "app", "app.js"), "console.log('hi')");
        File.WriteAllText(Path.Combine(root, ".env"), "KEY=secret");
        File.WriteAllText(Path.Combine(root, "node_modules", "x", "i.js"), "x");
        File.WriteAllText(Path.Combine(root, ".git", "config"), "x");
        File.WriteAllBytes(Path.Combine(root, "logo.bin"), [1, 2, 0, 3]);
        File.WriteAllText(Path.Combine(root, "big.txt"), new string('a', 300_000));

        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={root}"]);
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        try
        {
            await T("the tree lists project files and folders but never secrets, hidden folders or dependency folders", async () =>
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync("/api/v1/workspace/files"));
                var paths = doc.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("path").GetString()!).ToList();
                True(paths.Contains("index.html") && paths.Contains("app") && paths.Contains("app/app.js"), string.Join(",", paths));
                True(!paths.Any(p => p.Contains(".env") || p.Contains("node_modules") || p.Contains(".git")), "hidden things leaked: " + string.Join(",", paths));
                True(paths.IndexOf("app") < paths.IndexOf("index.html"), "folders come first");
            });
            await T("a file is returned as text; secrets, escapes and missing files are 404; binary is flagged; a huge file is cut", async () =>
            {
                using var ok = JsonDocument.Parse(await http.GetStringAsync("/api/v1/workspace/file?path=index.html"));
                True(ok.RootElement.GetProperty("text").GetString() == "<h1>Hi</h1>" && !ok.RootElement.GetProperty("binary").GetBoolean(), "text");
                foreach (var bad in new[] { ".env", "../x", "%2e%2e/x", "missing.txt", ".git/config", "app", "C:/Windows/win.ini" })
                {
                    using var res = await http.GetAsync("/api/v1/workspace/file?path=" + bad);
                    True((int)res.StatusCode == 404, $"{bad} -> {(int)res.StatusCode}");
                }
                using var bin = JsonDocument.Parse(await http.GetStringAsync("/api/v1/workspace/file?path=logo.bin"));
                True(bin.RootElement.GetProperty("binary").GetBoolean(), "binary flagged");
                using var big = JsonDocument.Parse(await http.GetStringAsync("/api/v1/workspace/file?path=big.txt"));
                True(big.RootElement.GetProperty("truncated").GetBoolean() && big.RootElement.GetProperty("text").GetString()!.Length == 200 * 1024, "cut at 200 KB");
            });
            await T("a built page may be framed only by the web app's own origin; other routes still refuse framing", async () =>
            {
                using var page = await http.GetAsync("/preview/index.html");
                var csp = string.Join(";", page.Headers.GetValues("Content-Security-Policy"));
                True(csp.Contains("frame-ancestors http://localhost:5173") && !page.Headers.Contains("X-Frame-Options"), csp);
                using var api = await http.GetAsync("/api/v1/health");
                True(api.Headers.GetValues("X-Frame-Options").Contains("DENY"), "the API still refuses framing");
            });
        }
        finally { await app.StopAsync(); try { Directory.Delete(root, true); } catch { } }
        return failed;
    }
}
