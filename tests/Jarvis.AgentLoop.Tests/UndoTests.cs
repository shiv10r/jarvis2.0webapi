using System.Text.Json;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

internal static class UndoTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Workspace, UndoStore, Task> body)
        {
            var root = Path.Combine(Path.GetTempPath(), "jarvis-undo-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(root);
            try { await body(new Workspace(root), new UndoStore()); Console.WriteLine($"PASS undo: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL undo: {name}: {e.Message}"); }
            finally { Directory.Delete(root, true); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        static async Task<string?> Write(Workspace ws, UndoStore store, string path, string content)
        {
            string? id = null;
            var tool = new UndoableWrite(WriteTools.Create(ws)[0], ws, store, (snapshot, _) => id = snapshot);
            await tool.RunAsync(JsonSerializer.SerializeToElement(new { path, content }), default);
            return id;
        }

        await T("undoing a new file removes it", async (ws, store) =>
        {
            var id = await Write(ws, store, "a/new.txt", "hello");
            True(id is not null, "no snapshot");
            True(store.Restore(ws, id!) == UndoResult.Restored, "restore");
            True(!File.Exists(Path.Combine(ws.Root, "a", "new.txt")), "still there");
        });

        await T("undoing an overwrite brings the old bytes back, once", async (ws, store) =>
        {
            File.WriteAllText(Path.Combine(ws.Root, "x.txt"), "old");
            var id = await Write(ws, store, "x.txt", "new");
            True(store.Restore(ws, id!) == UndoResult.Restored, "restore");
            True(File.ReadAllText(Path.Combine(ws.Root, "x.txt")) == "old", "content");
            True(store.Restore(ws, id!) == UndoResult.Gone, "a second undo did something");
        });

        await T("a file changed since the write is left alone", async (ws, store) =>
        {
            var id = await Write(ws, store, "x.txt", "mine");
            File.WriteAllText(Path.Combine(ws.Root, "x.txt"), "edited by the person");
            True(store.Restore(ws, id!) == UndoResult.ChangedSince, "result");
            True(File.ReadAllText(Path.Combine(ws.Root, "x.txt")) == "edited by the person", "the person's edit was lost");
        });

        await T("two writes undo newest first; the older one is refused until then", async (ws, store) =>
        {
            var first = await Write(ws, store, "x.txt", "one");
            var second = await Write(ws, store, "x.txt", "two");
            True(store.Restore(ws, first!) == UndoResult.ChangedSince, "older first");
            True(store.Restore(ws, second!) == UndoResult.Restored && store.Restore(ws, first!) == UndoResult.Restored, "in order");
            True(!File.Exists(Path.Combine(ws.Root, "x.txt")), "left behind");
        });

        await T("restoring never writes through a file somebody planted next to the target", async (ws, store) =>
        {
            File.WriteAllText(Path.Combine(ws.Root, "x.txt"), "old");
            var id = await Write(ws, store, "x.txt", "new");
            var planted = Path.Combine(ws.Root, "x.txt.jarvis-undo.tmp");
            File.WriteAllText(planted, "planted");
            True(store.Restore(ws, id!) == UndoResult.Restored, "restore");
            True(File.Exists(planted) && File.ReadAllText(planted) == "planted", "a predictable temp name was used");
            True(Directory.GetFiles(ws.Root).Length == 2, "a temp file was left behind");
        });

        await T("a refused write leaves no snapshot", async (ws, store) =>
        {
            True(await Write(ws, store, "../escape.txt", "x") is null, "escape");
            True(await Write(ws, store, ".env", "x") is null, "secret");
        });

        await T("the store stays within its size limit by forgetting the oldest", async (ws, _) =>
        {
            var small = new UndoStore(maxBytes: 30);
            File.WriteAllText(Path.Combine(ws.Root, "a.txt"), new string('a', 20));
            File.WriteAllText(Path.Combine(ws.Root, "b.txt"), new string('b', 20));
            var a = await Write(ws, small, "a.txt", "1");
            var b = await Write(ws, small, "b.txt", "2");
            True(small.Restore(ws, a!) == UndoResult.Gone, "the oldest was kept");
            True(small.Restore(ws, b!) == UndoResult.Restored, "the newest was dropped");
        });

        return failed;
    }
}
