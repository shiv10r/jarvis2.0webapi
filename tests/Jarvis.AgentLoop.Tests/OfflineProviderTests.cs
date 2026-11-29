using System.Diagnostics;
using Jarvis.AgentLoop;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>The offline brain: understands a few requests, and no input can make it burn CPU. Returns the number of failures.</summary>
internal static class OfflineProviderTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS offline: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL offline: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        async Task<List<ProviderChunk>> Ask(string text)
        {
            var l = new List<ProviderChunk>();
            await foreach (var c in new OfflineProvider().StreamAsync(new ProviderRequest("t", [new("user", text)]), default)) l.Add(c);
            return l;
        }
        string? Tool(List<ProviderChunk> c) => c.FirstOrDefault(x => x.Kind == ChunkKind.ToolCalls)?.ToolCalls![0].Name;

        await T("understands list, read, search and write", async () =>
        {
            True(Tool(await Ask("list the files")) == "fs.list", "list");
            True(Tool(await Ask("read README.md")) == "fs.read", "read");
            True(Tool(await Ask("search for TODO")) == "fs.search", "search");
            True(Tool(await Ask("write notes.txt: hello")) == "fs.write", "write");
            True(Tool(await Ask("tell me a joke")) is null, "unsupported gets help text");
        });
        await T("hostile whitespace input finishes fast (was 1 s at 2,000 spaces and 2.7 s at 8,000)", async () =>
        {
            foreach (var n in new[] { 2000, 8000, 80_000 })
            {
                var sw = Stopwatch.StartNew();
                await Ask("search x" + new string(' ', n) + "y");
                await Ask("read " + new string(' ', n) + "!");
                await Ask("write a.txt" + new string(' ', n));
                True(sw.ElapsedMilliseconds < 1500, $"{n} spaces took {sw.ElapsedMilliseconds} ms");
            }
        });
        await T("repeated and nested separators finish fast", async () =>
        {
            var sw = Stopwatch.StartNew();
            await Ask(string.Concat(Enumerable.Repeat("search ", 8000)));
            await Ask("find " + new string('\"', 20000));
            True(sw.ElapsedMilliseconds < 1500, $"took {sw.ElapsedMilliseconds} ms");
        });
        await T("text over 4,000 characters is not parsed at all", async () =>
        {
            True(Tool(await Ask("read README.md " + new string('x', 5000))) is null, "long input must give the help text");
        });
        return failed;
    }
}
