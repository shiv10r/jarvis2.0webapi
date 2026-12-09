using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Retrieval;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

public sealed record Note(string Id, string Text, DateTimeOffset At);

/// <summary>
/// Long-term memory: short notes the person approved, kept per user. A note can steer later answers, so saving or deleting one always needs
/// approval (T2), anything that looks like a secret is refused, and recalled notes are returned as data like any tool output.
/// </summary>
public sealed class MemoryBook(string? folder = null, int maxNotes = 200)
{
    public const int MaxNoteChars = 500;
    private readonly object _gate = new();
    private readonly Dictionary<string, List<Note>> _cache = new(StringComparer.Ordinal);

    public Note? Remember(string userId, string text)
    {
        var clean = text.Trim();
        if (clean.Length == 0 || clean.Length > MaxNoteChars || OutputRedactor.Redact(clean) != clean) return null;
        lock (_gate)
        {
            var notes = Load(userId);
            if (notes.FirstOrDefault(n => n.Text == clean) is { } same) return same;
            var note = new Note("note_" + Guid.NewGuid().ToString("N")[..10], clean, DateTimeOffset.UtcNow);
            notes.Add(note);
            while (notes.Count > maxNotes) notes.RemoveAt(0);
            Save(userId, notes);
            return note;
        }
    }

    public bool Forget(string userId, string id)
    {
        lock (_gate)
        {
            var notes = Load(userId);
            if (notes.RemoveAll(n => n.Id == id) == 0) return false;
            Save(userId, notes);
            return true;
        }
    }

    public IReadOnlyList<Note> List(string userId)
    {
        lock (_gate) return [.. Load(userId)];
    }

    private List<Note> Load(string userId)
    {
        if (_cache.TryGetValue(userId, out var notes)) return notes;
        notes = [];
        if (PathFor(userId) is { } path && File.Exists(path))
        {
            try { notes = JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(path)) ?? []; }
            catch (JsonException) { /* a damaged file starts an empty memory */ }
        }
        return _cache[userId] = notes;
    }

    private void Save(string userId, List<Note> notes)
    {
        if (PathFor(userId) is not { } path) return;
        Directory.CreateDirectory(folder!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(notes));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    // The file name is a hash of the user id, so no id can point outside the folder.
    private string? PathFor(string userId) =>
        folder is null ? null : Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId)))[..24] + ".memory.json");
}

public static class MemoryTools
{
    public static IReadOnlyList<IAgentTool> Create(MemoryBook book, string userId) =>
    [
        new Tool("memory.remember", "T2", "Save one short note the person asked you to remember for later conversations (max 500 characters, never secrets).",
            """{"type":"object","properties":{"text":{"type":"string","minLength":1,"maxLength":500}},"required":["text"]}""",
            args => book.Remember(userId, Text(args, "text")) is { } n ? new ToolResult(true, "remembered " + n.Id) : new ToolResult(false, "not_saved: empty, too long or looks like a secret")),
        new Tool("memory.recall", "T0", "Find notes the person asked you to remember. Use it when they refer to something you were told before.",
            """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}""",
            args => new ToolResult(true, Recall(book.List(userId), Text(args, "query")))),
        new Tool("memory.forget", "T2", "Delete one remembered note by its id.",
            """{"type":"object","properties":{"id":{"type":"string"}},"required":["id"]}""",
            args => book.Forget(userId, Text(args, "id")) ? new ToolResult(true, "forgotten") : new ToolResult(false, "no_such_note")),
    ];

    private static string Recall(IReadOnlyList<Note> notes, string query)
    {
        if (notes.Count == 0) return "no notes";
        var index = new Bm25Index(notes.Select(n => new Chunk(n.Id, 1, 1, n.Text)).ToList());
        var hits = index.Search(query, 5).Select(h => notes.First(n => n.Id == h.Chunk.Path)).ToList();
        if (hits.Count == 0) hits = notes.TakeLast(5).ToList();
        return string.Join('\n', hits.Select(n => $"{n.Id}: {n.Text}"));
    }

    private static string Text(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private sealed class Tool(string name, string tier, string description, string schema, Func<JsonElement, ToolResult> run) : IAgentTool
    {
        public ToolSpec Spec { get; } = new(name, description, schema);
        public string Tier => tier;
        public Task<ToolResult> RunAsync(JsonElement args, CancellationToken ct) => Task.FromResult(run(args));
    }
}
