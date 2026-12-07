using Jarvis.AgentLoop.Tools;
using Jarvis.AgentLoop.Workflows;

namespace Jarvis.AgentLoop.Tests;

/// <summary>The tester role: it must notice a file a model cut off halfway, not only a file that is missing.</summary>
internal static class WorkspaceChecksTests
{
    public static Task<int> Run()
    {
        var failed = 0;
        var root = Path.Combine(Path.GetTempPath(), "jarvis-checks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var ws = new Workspace(root);
        void Write(string name, string text) => File.WriteAllText(Path.Combine(root, name), text);
        IReadOnlyList<string> Check(params string[] files) => WorkspaceChecks.Check(ws, new PlanTask("t", "d", files));
        void T(string name, Action body)
        {
            try { body(); Console.WriteLine($"PASS checks: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL checks: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        try
        {
            T("a complete page and stylesheet pass", () =>
            {
                Write("ok.html", "<!DOCTYPE html>\n<html><head><title>x</title></head><body><p>hi</p></body></html>\n");
                Write("ok.css", "body { color: red; }\n@media (max-width: 600px) { p { margin: 0; } }\n");
                True(Check("ok.html", "ok.css").Count == 0, string.Join("; ", Check("ok.html", "ok.css")));
            });
            T("a page that stops halfway is reported with what is missing", () =>
            {
                Write("cut.html", "<!DOCTYPE html><html><body><section><h2>Hours</h2><p>Monday to");
                var p = Check("cut.html");
                True(p.Count == 1 && p[0].Contains("cut off") && p[0].Contains("</html>"), string.Join("; ", p));
                Write("nobody.html", "<html><body><p>x</p>");
                True(Check("nobody.html").Any(x => x.Contains("cut off")), "an unclosed page passed");
            });
            T("a stylesheet that stops inside a rule is reported", () =>
            {
                Write("cut.css", "body { color: red; }\nh1 { font-size: 3rem;");
                var p = Check("cut.css");
                True(p.Count == 1 && p[0].Contains("cut off"), string.Join("; ", p));
                Write("braces-in-text.css", "a::after { content: \"}\"; }\n/* } stray in a comment */\n");
                True(Check("braces-in-text.css").Count == 0, "a brace inside a string or comment was counted");
            });
            T("a fragment without a document is not asked to be a whole page", () =>
            {
                Write("frag.html", "<div class=\"card\"><p>part of a page</p></div>");
                True(Check("frag.html").Count == 0, string.Join("; ", Check("frag.html")));
            });
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        return Task.FromResult(failed);
    }
}
