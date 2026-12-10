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
            T("a wrong import path says where the file really is", () =>
            {
                Directory.CreateDirectory(Path.Combine(root, "w", "components"));
                Write("w/components/Menu.js", "export default 1;");
                Write("w/App.js", "import Menu from \"./Menu.js\";");
                var p = Check("w/App.js");
                True(p.Count == 1 && p[0].Contains("./components/Menu.js"), string.Join("; ", p));
                Write("w/components/secrets.json", "{}");
                Write("w/Two.js", "import s from \"./secrets.json\";");
                True(!Check("w/Two.js").Any(x => x.Contains("components/secrets.json")), "a secret file was pointed at");
            });
            T("a script that imports a stylesheet is reported", () =>
            {
                Write("css.css", "p { margin: 0; }");
                Write("c1.js", "import './css.css';");
                True(Check("c1.js").Any(x => x.Contains("cannot do")), string.Join("; ", Check("c1.js")));
            });
            T("a file that uses React without importing it is reported", () =>
            {
                Write("m1.js", "const { createRoot } = React;\nReact.createElement('div');\n");
                True(Check("m1.js").Any(x => x.Contains("never imports it")), string.Join("; ", Check("m1.js")));
                Write("m2.js", "import React from \"https://esm.sh/react@18\";\nReact.createElement('div');\n");
                True(Check("m2.js").Count == 0, string.Join("; ", Check("m2.js")));
            });
            T("an import of a name the other file does not export, or of a file that is not there, is reported", () =>
            {
                Directory.CreateDirectory(Path.Combine(root, "src", "components"));
                Write("src/html.js", "export const htmlTemplate = `<div></div>`;\nexport default htmlTemplate;\n");
                Write("src/components/A.js", "import React from \"https://esm.sh/react@18\";\nimport { html } from \"../html.js\";\nexport default function A() { return html`<p>x</p>`; }\n");
                var p = Check("src/components/A.js");
                True(p.Count == 1 && p[0].Contains("{ html }") && p[0].Contains("does not export"), string.Join("; ", p));
                Write("src/html.js", "import React from \"https://esm.sh/react@18\";\nexport const html = (s) => s;\nexport default React;\n");
                True(Check("src/components/A.js").Count == 0, string.Join("; ", Check("src/components/A.js")));
                Write("src/components/B.js", "import C from \"./C.js\";\nimport { x as y, z } from '../html.js';\nexport default function B() { return C; }\n");
                var q = Check("src/components/B.js");
                True(q.Any(x => x.Contains("C.js") && x.Contains("does not exist")) && q.Any(x => x.Contains("{ x }")) && q.Any(x => x.Contains("{ z }")), string.Join("; ", q));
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
