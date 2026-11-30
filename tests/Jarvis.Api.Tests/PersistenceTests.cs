using Jarvis.Api.Services;
using Jarvis.Contracts;

namespace Jarvis.Api.Tests;

/// <summary>Finished runs survive a restart; nothing unsafe or damaged on disk can hurt the server.</summary>
internal static class PersistenceTests
{
    private static CreateRunRequest Req(string text) => new(null, null, "ask", new RunInput("text", text));

    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, Action body)
        {
            try { body(); Console.WriteLine($"PASS persistence: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL persistence: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        string Dir() => Path.Combine(AppContext.BaseDirectory, "persist-" + Guid.NewGuid().ToString("N")[..8]);

        T("a finished run, its events and its owner come back after a restart", () =>
        {
            var dir = Dir();
            var first = new RunStore(new FileRunArchive(dir));
            var run = first.Create(Req("list the files"));
            first.SetOwner(run.Id, "usr_owner", false);
            first.AppendStatus(run.Id, "running");
            first.Append(run.Id, "reply.final", new { text = "done" });
            first.AppendStatus(run.Id, "succeeded");

            var second = new RunStore(new FileRunArchive(dir));
            True(second.Get(run.Id) is { Status: "succeeded" }, "run not restored");
            True(second.EventsAfter(run.Id, 0).Count == first.EventsAfter(run.Id, 0).Count, "events differ");
            True(second.CanSee(run.Id, "usr_owner", false) && !second.CanSee(run.Id, "usr_other", false), "owner not restored");
            True(second.Append(run.Id, "voice.state", new { state = "idle" })!.Seq == first.EventsAfter(run.Id, 0).Count + 1, "sequence does not continue");
        });

        T("a run that never finished is not saved (a restart does not resurrect half a run)", () =>
        {
            var dir = Dir();
            var first = new RunStore(new FileRunArchive(dir));
            var run = first.Create(Req("still going"));
            first.AppendStatus(run.Id, "running");
            True(new RunStore(new FileRunArchive(dir)).Get(run.Id) is null, "unfinished run was restored");
        });

        T("a stopped run is saved as cancelled", () =>
        {
            var dir = Dir();
            var first = new RunStore(new FileRunArchive(dir));
            var run = first.Create(Req("stop me"));
            first.Cancel(run.Id);
            var restored = new RunStore(new FileRunArchive(dir));
            True(restored.Get(run.Id)?.Status == "cancelled", "not cancelled");
            True(restored.AppendStatus(run.Id, "running") is null, "a cancelled run changed again");
        });

        T("a damaged file, an oversized file and an oddly named file are skipped, not fatal", () =>
        {
            var dir = Dir();
            var archive = new FileRunArchive(dir);
            File.WriteAllText(Path.Combine(dir, "run_aaaaaaaaaa.json"), "{ not json");
            File.WriteAllText(Path.Combine(dir, "run_..%2f..%2fx.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "run_bbbbbbbbbb.json"), new string(' ', 6 * 1024 * 1024));
            True(archive.LoadAll().Count == 0, "bad files were loaded");
            var store = new RunStore(archive);
            True(store.List(null, null).Count == 0, "store not empty");
        });

        T("an unsafe run id is never turned into a path", () =>
        {
            var archive = new FileRunArchive(Dir());
            var threw = false;
            try { archive.Save(new ArchivedRun(new RunDetail("../../evil", null, "ask", "succeeded", "t", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, [], null), [], null, false)); }
            catch (ArgumentException) { threw = true; }
            True(threw, "an unsafe id was accepted");
        });

        T("when the store evicts old runs, their files go too", () =>
        {
            var dir = Dir();
            var store = new RunStore(new FileRunArchive(dir));
            for (var i = 0; i < RunStore.MaxRuns + 5; i++) { var r = store.Create(Req("r" + i)); store.AppendStatus(r.Id, "succeeded"); }
            True(Directory.GetFiles(dir, "run_*.json").Length <= RunStore.MaxRuns + 1, "files not cleaned: " + Directory.GetFiles(dir, "run_*.json").Length);
        });

        T("file contents never reach the archive: approval previews and tool result summaries are dropped, the conversation stays", () =>
        {
            var dir = Dir();
            var first = new RunStore(new FileRunArchive(dir));
            var run = first.Create(Req("write notes.txt: top-secret-body"));
            first.Append(run.Id, "approval.requested", new { approvalId = "apr_1", title = "Allow fs.write?", preview = new { tool = "fs.write", args = "{\"content\":\"top-secret-body\"}" } });
            first.Append(run.Id, "tool.call", new { callId = "c1", phase = "finished", tool = "fs.read", resultSummary = "API_KEY=hunter2" });
            first.Append(run.Id, "reply.final", new { markdown = "Done." });
            first.AppendStatus(run.Id, "succeeded");
            var onDisk = File.ReadAllText(Directory.GetFiles(dir, "run_*.json").Single());
            using var saved = System.Text.Json.JsonDocument.Parse(onDisk);
            var events = saved.RootElement.GetProperty("events").EnumerateArray().ToList();
            var approval = events.Single(e => e.GetProperty("type").GetString() == "approval.requested").GetProperty("data");
            True(approval.GetProperty("preview").EnumerateObject().Count() == 0, "the approval preview (full write arguments) reached the archive");
            var call = events.Single(e => e.GetProperty("type").GetString() == "tool.call").GetProperty("data");
            True(call.GetProperty("resultSummary").ValueKind == System.Text.Json.JsonValueKind.Null && !onDisk.Contains("hunter2"), "a tool result summary reached the archive");
            True(onDisk.Contains("Done.") && onDisk.Contains("fs.read") && onDisk.Contains("Allow fs.write?"), "the conversation or the step list was lost");
            True(first.EventsAfter(run.Id, 0).Any(e => e.Data.GetRawText().Contains("hunter2")), "the live run lost its own data (only the file must be redacted)");
        });

        T("a failing archive never breaks a run and is logged (error type only, no run content)", () =>
        {
            var log = new CapturingLogger();
            var store = new RunStore(new BrokenArchive(), log);
            var run = store.Create(Req("secret-text-xyz"));
            store.AppendStatus(run.Id, "succeeded"); // must not throw
            True(store.Get(run.Id)?.Status == "succeeded", "the run did not finish");
            True(log.Lines.Count == 1 && log.Lines[0].Contains("IOException") && !log.Lines[0].Contains("secret-text-xyz"), "log: " + string.Join("|", log.Lines));
        });

        T("saves are strictly ordered: a slow save can never be overtaken by an older snapshot, so the newest state is always last", () =>
        {
            var archive = new SlowRecordingArchive();
            var store = new RunStore(archive);
            var run = store.Create(Req("race"));
            store.AppendStatus(run.Id, "succeeded");
            Parallel.For(0, 40, i => store.Append(run.Id, "voice.state", new { state = "idle", n = i }));
            var counts = archive.EventCounts.ToList();
            True(counts.Count >= 2, "expected several saves, got " + counts.Count);
            True(counts.Zip(counts.Skip(1)).All(p => p.First <= p.Second), "an older snapshot was saved after a newer one: " + string.Join(",", counts));
            True(counts[^1] == store.EventsAfter(run.Id, 0).Count, $"the last save held {counts[^1]} events, the run has {store.EventsAfter(run.Id, 0).Count}");
        });

        return Task.FromResult(failed);
    }

    /// <summary>Takes a few milliseconds per save (so saves overlap) and records how many events each saved snapshot held, in the order saved.</summary>
    private sealed class SlowRecordingArchive : IRunArchive
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<int> _counts = new();
        public IEnumerable<int> EventCounts => _counts;
        public void Save(ArchivedRun run) { Thread.Sleep(3); _counts.Enqueue(run.Events.Count); }
        public IReadOnlyList<ArchivedRun> LoadAll() => [];
        public void Delete(string runId) { }
    }

    private sealed class BrokenArchive : IRunArchive
    {
        public void Save(ArchivedRun run) => throw new IOException("disk full");
        public IReadOnlyList<ArchivedRun> LoadAll() => [];
        public void Delete(string runId) { }
    }

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
