using Jarvis.Api;
using Jarvis.Api.Services;

namespace Jarvis.Api.Tests;

/// <summary>The preview page (what Jarvis built) and the spoken text that never reads code aloud.</summary>
internal static class PreviewTests
{
    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS preview: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL preview: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("spoken text: code, tables and long lists are never read aloud", async () =>
        {
            var spoken = SpokenText.For("Here is the app:\n\n```jsx\nconst a = 1;\nexport default App;\n```\n\n| File | Purpose |\n|---|---|\n| App.jsx | main |\n\nDone.");
            True(!spoken.Contains("const a") && !spoken.Contains("App.jsx") && !spoken.Contains('|') && !spoken.Contains("```"), spoken);
            True(spoken.Contains("Here is the app") && spoken.EndsWith("The details are on the screen."), spoken);
            True(SpokenText.For("Hello there, friend.") == "Hello there, friend.", "a short plain answer is spoken as is");
            True(SpokenText.For("") == "", "empty stays empty");
            var longText = string.Join(" ", Enumerable.Repeat("This is one sentence.", 60));
            var cut = SpokenText.For(longText);
            True(cut.Length < SpokenText.MaxChars + 60 && cut.EndsWith("The details are on the screen."), "long text is cut: " + cut.Length);
            True(!SpokenText.For("**Bold** and `code` and [a link](https://x.y/z).").Contains('*') && SpokenText.For("a [link](https://x.y/z).").Contains("a link."), "markdown marks removed, link text kept");
            await Task.CompletedTask;
        });

        var root = Path.Combine(Path.GetTempPath(), "jarvis-preview-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "app"));
        File.WriteAllText(Path.Combine(root, "app", "index.html"), "<h1>Forms dashboard</h1><script src=\"app.js\"></script>");
        File.WriteAllText(Path.Combine(root, "app", "app.js"), "console.log('hi')");
        File.WriteAllText(Path.Combine(root, "app", "notes.exe"), "nope");
        File.WriteAllText(Path.Combine(root, ".env"), "SECRET=1");
        var local = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={root}"]);
        await local.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(local.Urls.First()) };
        try
        {
            await T("a built page is served with its own policy: scripts only from itself and public CDNs, no calls to the API", async () =>
            {
                using var res = await http.GetAsync("/preview/app/index.html");
                True((int)res.StatusCode == 200 && (await res.Content.ReadAsStringAsync()).Contains("Forms dashboard"), "status " + (int)res.StatusCode);
                var csp = string.Join(";", res.Headers.GetValues("Content-Security-Policy"));
                True(csp.Contains("https://esm.sh") && csp.Contains("connect-src https://esm.sh") && !csp.Contains("connect-src 'self'"), csp);
                True(res.Headers.GetValues("X-Content-Type-Options").Contains("nosniff"), "nosniff");
                using var js = await http.GetAsync("/preview/app/app.js");
                True((int)js.StatusCode == 200 && js.Content.Headers.ContentType!.MediaType == "text/javascript", "js type");
                using var dir = await http.GetAsync("/preview/app/");
                True((int)dir.StatusCode == 200, "a folder serves its index.html");
            });
            await T("secrets, escapes, other file types and non-GET are refused", async () =>
            {
                foreach (var bad in new[] { "/preview/.env", "/preview/../x", "/preview/app/notes.exe", "/preview/%2e%2e/secret", "/preview/app/missing.html" })
                {
                    using var res = await http.GetAsync(bad);
                    True((int)res.StatusCode is 404 or 400, $"{bad} -> {(int)res.StatusCode}");
                }
                using var post = await http.PostAsync("/preview/app/index.html", new StringContent(""));
                True((int)post.StatusCode is 404 or 405, "POST -> " + (int)post.StatusCode);
            });
        }
        finally { await local.StopAsync(); try { Directory.Delete(root, true); } catch { } }

        var prod = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Environment=production", "--Jarvis:OwnerToken=owner-token-preview-9a1c4", $"--Jarvis:WorkspaceRoot={Path.GetTempPath()}"]);
        await prod.StartAsync();
        try
        {
            await T("outside local mode previews answer 404 until they have a proper sign-in", async () =>
            {
                using var ph = new HttpClient { BaseAddress = new Uri(prod.Urls.First()) };
                using var res = await ph.GetAsync("/preview/index.html");
                True((int)res.StatusCode == 404, "status " + (int)res.StatusCode);
            });
        }
        finally { await prod.StopAsync(); }
        return failed;
    }
}
