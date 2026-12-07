using System.Security.Cryptography;
using System.Text.Json;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

public enum UndoResult { Restored, ChangedSince, Gone, Refused }

/// <summary>
/// What each file looked like before Jarvis wrote it, kept in memory up to a size limit. A restore happens only when the file still holds
/// exactly what Jarvis wrote, so undo can never destroy a change someone else made, and the path goes through the workspace jail again.
/// </summary>
public sealed class UndoStore(int maxBytes = 20_000_000, int maxEntries = 500)
{
    private sealed record Entry(string Path, byte[]? Before, string WrittenHash);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private long _bytes;

    public string Add(string relativePath, byte[]? before, byte[] written)
    {
        var id = "snap_" + Guid.NewGuid().ToString("N")[..16];
        lock (_gate)
        {
            _entries[id] = new Entry(relativePath, before, Hash(written));
            _order.Enqueue(id);
            _bytes += before?.Length ?? 0;
            while (_order.Count > 0 && (_bytes > maxBytes || _entries.Count > maxEntries))
                if (_entries.Remove(_order.Dequeue(), out var old)) _bytes -= old.Before?.Length ?? 0;
        }
        return id;
    }

    public UndoResult Restore(Workspace ws, string id)
    {
        lock (_gate) // one restore at a time: two undos of the same file cannot interleave
        {
            if (!_entries.TryGetValue(id, out var e)) return UndoResult.Gone;
            if (ws.Resolve(e.Path, out _) is not { } full) return UndoResult.Refused;
            if (!File.Exists(full) || Hash(File.ReadAllBytes(full)) != e.WrittenHash) return UndoResult.ChangedSince;
            if (e.Before is null) File.Delete(full);
            else
            {
                // A random name that must not exist yet: nothing planted in the folder can redirect this write somewhere else.
                var temp = Path.Combine(Path.GetDirectoryName(full)!, ".jarvis-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) stream.Write(e.Before);
                    File.Move(temp, full, overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            _entries.Remove(id);
            _bytes -= e.Before?.Length ?? 0;
            return UndoResult.Restored;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

/// <summary>fs.write with a memory: records how the file looked before, then lets the real tool write. Same tier, same arguments, same checks.</summary>
public sealed class UndoableWrite(IAgentTool inner, Workspace ws, UndoStore store, Action<string, string> recorded, WriteLedger? ledger = null) : IAgentTool
{
    private const long MaxRemembered = 2_000_000;

    public ToolSpec Spec => inner.Spec;
    public string Tier => inner.Tier;

    public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct)
    {
        var path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        var full = path is null ? null : ws.Resolve(path, out _);
        var existed = full is not null && File.Exists(full);
        // A very large file is not remembered, so it cannot be undone; the write itself still follows the normal rules.
        var before = existed && new FileInfo(full!).Length <= MaxRemembered ? await File.ReadAllBytesAsync(full!, ct) : null;
        var result = await inner.RunAsync(args, ct);
        if (result.Ok && full is not null && File.Exists(full) && (!existed || before is not null))
        {
            var relative = Path.GetRelativePath(ws.Root, full).Replace('\\', '/');
            var written = await File.ReadAllBytesAsync(full, CancellationToken.None);
            ledger?.Record(ws.Root, relative, written);
            recorded(store.Add(relative, before, written), relative);
        }
        return result;
    }
}
