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

        await T("write policy: new plain web files go through; code-like files, dot-folders, a run that read the web and overwrites of other files ask", async () =>
        {
            var wroot = Path.Combine(Path.GetTempPath(), "jarvis-wp-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(wroot);
            File.WriteAllText(Path.Combine(wroot, "existing.html"), "x");
            var ws = new Jarvis.AgentLoop.Tools.Workspace(wroot);
            try
            {
                foreach (var ok in new[] { "dash1/index.html", "dash1/app.js", "notes/style.css", "readme.md", "data/items.json", "a.txt" })
                    True(WritePolicy.AutoAllow(ws, ok, tainted: false, ownFileInConversation: false, createdSoFar: 0), "should be allowed: " + ok);
                foreach (var ask in new[] { "package.json", "app/package.json", "x/tsconfig.json", "Directory.Build.targets", "tests/setup.test.js", "a.spec.mjs", ".github/workflows/x.yml", ".vscode/tasks.json", "run.ps1", "build.sh", "x.bat", "Dockerfile", "app.exe", "noext", ".env", "..\\x.html", "/abs.html" })
                    True(!WritePolicy.AutoAllow(ws, ask, tainted: false, ownFileInConversation: false, createdSoFar: 0), "should ask: " + ask);
                foreach (var tool in new[] { "vite.config.js", "app/postcss.config.mjs", "eslint.config.js", "jest.config.json", "babel.config.json", "webpack.config.js", "karma.conf.js", "vitest.workspace.js",
                    "babelrc.json", "app/eslintrc.js", "gulpfile.js", "Gruntfile.js", "Properties/launchSettings.json", "composer.json", "deno.json", "turbo.json", "nodemon.json", "node_modules/pkg/index.js" })
                    True(!WritePolicy.AutoAllow(ws, tool, false, false, 0), "a file a tool runs by itself must ask: " + tool);
                foreach (var ok in new[] { "src.js", "arc.js", "configure.html", "my-config-page.html" })
                    True(WritePolicy.AutoAllow(ws, ok, false, false, 0), "an ordinary name was refused: " + ok);
                var taint = new TaintBook();
                taint.Mark("run_a", "owner|chat_1");
                True(taint.IsTainted("run_a", "owner|chat_1") && taint.IsTainted("run_b", "owner|chat_1"), "a later run of the same conversation must still ask");
                True(!taint.IsTainted("run_c", "owner|chat_2") && !taint.IsTainted("run_c", null), "another conversation is not affected");
                taint.EndRun("run_a");
                True(taint.IsTainted("run_a", "owner|chat_1") && !taint.IsTainted("run_a", null), "ending a run forgets the run, not the conversation");
                True(!WritePolicy.AutoAllow(ws, "existing.html", false, false, 0), "overwriting a file Jarvis did not make asks");
                True(WritePolicy.AutoAllow(ws, "existing.html", false, true, 0), "editing a file Jarvis made in this conversation does not ask");
                True(!WritePolicy.AutoAllow(ws, "dash1/index.html", tainted: true, false, 0), "after the web was read every write asks");
                True(!WritePolicy.AutoAllow(ws, "existing.html", tainted: true, true, 0), "tainted wins over own-file");
                True(!WritePolicy.AutoAllow(ws, "dash1/index.html", false, false, WritePolicy.MaxNewFilesPerRun), "the per-run limit ends the automatic writes");
            }
            finally { try { Directory.Delete(wroot, true); } catch { } }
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
                True(csp.Contains("sandbox allow-scripts allow-same-origin") && !csp.Contains("allow-top-navigation") && !csp.Contains("allow-popups") && !csp.Contains("allow-forms") && csp.Contains("form-action 'none'") && csp.Contains("script-src 'self' 'unsafe-inline' https://esm.sh") && !csp.Contains("unpkg") && csp.Contains("connect-src https://esm.sh") && !csp.Contains("connect-src 'self'"), csp);
                True(res.Headers.GetValues("X-Content-Type-Options").Contains("nosniff"), "nosniff");
                using var js = await http.GetAsync("/preview/app/app.js");
                True((int)js.StatusCode == 200 && js.Content.Headers.ContentType!.MediaType == "text/javascript", "js type");
                using var asked = new HttpRequestMessage(HttpMethod.Get, "/preview/app/app.js");
                asked.Headers.TryAddWithoutValidation("Origin", "https://some-other-site.example");
                using var other = await http.SendAsync(asked);
                True(!other.Headers.Contains("Access-Control-Allow-Origin"), "another website may read workspace files");
                True(other.Headers.TryGetValues("Cross-Origin-Resource-Policy", out var policy) && policy.Single() == "same-origin", "another website may embed workspace files");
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
