using System.Collections.Concurrent;
using System.Text.Json;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.Api.Services;

/// <summary>One "did it work?" answer from the owner about one run. This is the training data: what was asked, what happened, and what the person said.</summary>
public sealed record FeedbackEntry(string Id, DateTimeOffset At, string RunId, string Rating, string? Note, string Title, string Status, string? Reply);

/// <summary>
/// Keeps the owner's feedback so failures can become eval cases later. With Jarvis:DataDir set each entry is also appended to feedback.jsonl (one JSON object per line);
/// otherwise it stays in memory (the last 500). Every free-text field passes the secret redactor first, is cut short, and has control characters removed,
/// so a pasted key or a log line cannot end up in the file.
/// </summary>
public sealed class FeedbackStore(string? dataDir)
{
    public const int MaxEntries = 500;
    public const int MaxNoteChars = 500;
    private readonly ConcurrentQueue<FeedbackEntry> _recent = new();
    private readonly object _fileGate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = OutputRedactor.Redact(new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray())).Trim();
        return t.Length > max ? t[..max] + "…" : t;
    }

    public FeedbackEntry Add(string runId, string rating, string? note, string title, string status, string? reply)
    {
        var entry = new FeedbackEntry("fb_" + Guid.NewGuid().ToString("N")[..10], DateTimeOffset.UtcNow, runId, rating,
            Clean(note, MaxNoteChars) is { Length: > 0 } n ? n : null, Clean(title, 120), status, Clean(reply, 600) is { Length: > 0 } r ? r : null);
        _recent.Enqueue(entry);
        while (_recent.Count > MaxEntries && _recent.TryDequeue(out _)) { }
        if (!string.IsNullOrEmpty(dataDir))
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                lock (_fileGate) File.AppendAllText(Path.Combine(dataDir, "feedback.jsonl"), JsonSerializer.Serialize(entry, Json) + "\n");
            }
            catch (IOException) { /* the in-memory copy still exists; a full disk must not break the app */ }
        }
        return entry;
    }

    public IReadOnlyList<FeedbackEntry> Recent(int limit) => _recent.Reverse().Take(Math.Clamp(limit, 1, 100)).ToList();
}
