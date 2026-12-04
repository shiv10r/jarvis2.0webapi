using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>The instant advice after a write: a style string in a script (which blanks a React page) is flagged; correct code and other files are not.</summary>
internal static class WriteAdviceTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS write-advice: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL write-advice: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        await T("a style string inside a script is flagged, object styles and class names are not", async () =>
        {
            True(WriteTools.Advice("app.js", "html`<div style=\"color: red; margin: 4px\">x</div>`").StartsWith("\nWARNING"), "string style flagged");
            True(WriteTools.Advice("dir/app.MJS", "html`<p style='font-weight:bold'>x</p>`").Contains("WARNING"), "single quotes and upper-case extension");
            True(WriteTools.Advice("app.js", "html`<div style=${{ color: 'red' }}>x</div>`") == "", "object style is fine");
            True(WriteTools.Advice("app.js", "html`<div class=\"card\" id=\"a\">x</div>`") == "", "classes are fine");
            True(WriteTools.Advice("index.html", "<div style=\"color: red\">plain html styles are fine</div>") == "", "plain html is fine");
            True(WriteTools.Advice("notes.md", "style=\"a:b\"") == "", "other files are not checked");
            await Task.CompletedTask;
        });

        await T("the write result still starts with the plain sentence and puts the advice on a new line", async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "jarvis-adv-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(root);
            try
            {
                var tool = WriteTools.Create(new Workspace(root))[0];
                var bad = await tool.RunAsync(JsonDocument.Parse("{\"path\":\"a/app.js\",\"content\":\"x = `<i style=\\\"color:red\\\"></i>`\"}").RootElement.Clone(), default);
                True(bad.Ok && bad.Output.StartsWith("wrote ") && bad.Output.Split('\n')[0].EndsWith("bytes to a/app.js") && bad.Output.Contains("WARNING"), bad.Output);
                var good = await tool.RunAsync(JsonDocument.Parse("{\"path\":\"a/ok.js\",\"content\":\"const a = 1\"}").RootElement.Clone(), default);
                True(good.Ok && !good.Output.Contains('\n'), good.Output);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
            await Task.CompletedTask;
        });
        return failed;
    }
}
