using System.Text.Json;
using Jarvis.AgentLoop.Retrieval;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Document search: BM25 ranking, chunking, and the docs.search tool inside the workspace rules. Returns the number of failures.</summary>
internal static class DocsSearchTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS docs: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL docs: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        static Chunk C(string path, string text) => new(path, 1, 1, text);

        await T("tokenizing lower-cases, splits on punctuation and drops very common words", () =>
        {
            var t = Bm25Index.Tokenize("The Quick-Brown fox, and the 3 dogs!");
            True(string.Join(",", t) == "quick,brown,fox,dogs", string.Join(",", t));
            return Task.CompletedTask;
        });

        await T("a chunk with the rare query word beats one with only the common word", () =>
        {
            var idx = new Bm25Index([C("a.md", "deploy the service every friday"), C("b.md", "the service restarts quickly"), C("c.md", "the service logs to disk"), C("d.md", "kubernetes deploy notes")]);
            var hits = idx.Search("kubernetes service", 4);
            True(hits[0].Chunk.Path == "d.md", "best was " + hits[0].Chunk.Path);
            return Task.CompletedTask;
        });

        await T("more occurrences rank higher, and a long padded chunk does not win by length", () =>
        {
            var padded = "alpha " + string.Join(" ", Enumerable.Repeat("filler", 300));
            var idx = new Bm25Index([C("long.md", padded), C("short.md", "alpha alpha beta")]);
            True(idx.Search("alpha", 2)[0].Chunk.Path == "short.md", "length normalisation failed");
            return Task.CompletedTask;
        });

        await T("chunks that share no word with the query are never returned; empty or all-common queries return nothing", () =>
        {
            var idx = new Bm25Index([C("a.md", "apples and oranges")]);
            True(idx.Search("zebra", 5).Count == 0, "unrelated chunk returned");
            True(idx.Search("the and of", 5).Count == 0, "stop words matched");
            True(idx.Search("", 5).Count == 0 && new Bm25Index([]).Search("apples", 5).Count == 0, "empty cases");
            return Task.CompletedTask;
        });

        await T("results are limited to k and ordered best first", () =>
        {
            var idx = new Bm25Index(Enumerable.Range(0, 20).Select(i => C($"f{i}.md", string.Join(" ", Enumerable.Repeat("token", i + 1)))).ToList());
            var hits = idx.Search("token", 3);
            True(hits.Count == 3 && hits[0].Score >= hits[1].Score && hits[1].Score >= hits[2].Score, "not top 3 in order");
            return Task.CompletedTask;
        });

        await T("long files split into overlapping chunks with correct 1-based line ranges", () =>
        {
            var lines = Enumerable.Range(1, 70).Select(i => "line " + i).ToList();
            var chunks = WorkspaceCorpus.Split("big.md", lines).ToList();
            True(chunks[0].StartLine == 1 && chunks[0].EndLine == 30, $"first {chunks[0].StartLine}-{chunks[0].EndLine}");
            True(chunks[1].StartLine == 26, "second chunk should overlap by 5 lines, starts " + chunks[1].StartLine);
            True(chunks[^1].EndLine == 70, "last chunk ends at " + chunks[^1].EndLine);
            return Task.CompletedTask;
        });

        var root = Path.Combine(AppContext.BaseDirectory, "docs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "guide"));
        Directory.CreateDirectory(Path.Combine(root, "node_modules"));
        File.WriteAllText(Path.Combine(root, "README.md"), "# Jarvis\nJarvis is a voice agent that plans tasks and asks before it writes files.");
        File.WriteAllText(Path.Combine(root, "guide", "approvals.md"), "# Approvals\nEvery write needs a tap. The approval card shows the exact arguments before you approve.");
        File.WriteAllText(Path.Combine(root, ".env"), "SECRET_TOKEN=approvals-token-xyz");
        File.WriteAllText(Path.Combine(root, "node_modules", "pkg.md"), "approvals inside node_modules must be skipped");
        File.WriteAllBytes(Path.Combine(root, "blob.txt"), [65, 0, 66, 0]);
        var tool = new DocsSearchTool(new Workspace(root));
        JsonElement Args(string q) => JsonDocument.Parse(JsonSerializer.Serialize(new { query = q })).RootElement.Clone();

        await T("docs.search finds the right passage and cites path:lines", async () =>
        {
            var r = await tool.RunAsync(Args("how do approvals work"), default);
            True(r.Ok, "tool failed: " + r.Output);
            True(r.Output.Contains("guide/approvals.md:1-2"), "no citation: " + r.Output);
            True(r.Output.Contains("exact arguments"), "snippet missing");
        });

        await T("docs.search never reads secret files, skipped folders or binary files", async () =>
        {
            var r = await tool.RunAsync(Args("approvals token xyz node_modules"), default);
            True(!r.Output.Contains("approvals-token-xyz") && !r.Output.Contains("SECRET_TOKEN"), "a secret file was searched");
            True(!r.Output.Contains("node_modules"), "a skipped folder was searched");
        });

        await T("docs.search cites paths relative to the workspace, never absolute ones", async () =>
        {
            var r = await tool.RunAsync(Args("voice agent"), default);
            True(!r.Output.Contains(root, StringComparison.OrdinalIgnoreCase) && !r.Output.Contains(":\\"), "absolute path leaked: " + r.Output);
        });

        await T("docs.search with no match says so, and bad queries are rejected", async () =>
        {
            True((await tool.RunAsync(Args("zzqxv"), default)).Output.StartsWith("no passages matched"), "no-match text");
            True(!(await tool.RunAsync(Args(""), default)).Ok, "empty query accepted");
            True(!(await tool.RunAsync(Args(new string('a', 400)), default)).Ok, "oversized query accepted");
            True(!(await tool.RunAsync(JsonDocument.Parse("{}").RootElement.Clone(), default)).Ok, "missing query accepted");
        });

        return failed;
    }
}
