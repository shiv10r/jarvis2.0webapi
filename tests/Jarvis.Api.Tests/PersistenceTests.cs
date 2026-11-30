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

        return Task.FromResult(failed);
    }
}
