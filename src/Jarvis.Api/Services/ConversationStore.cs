using System.Text.RegularExpressions;
using Jarvis.Providers;

namespace Jarvis.Api.Services;

/// <summary>
/// Short-term memory: the last few question-and-answer pairs of a conversation, so a follow-up like "now read it" has context.
/// Only plain user and assistant text is kept (never tool output, which is untrusted data). A conversation belongs to the user who
/// started it: the user id is part of the key, so another user who guesses the id reads nothing. Bounded in turns, characters and count.
/// </summary>
public sealed partial class ConversationStore
{
    public const int MaxTurns = 10;
    public const int MaxCharsPerMessage = 2000;
    public const int MaxConversations = 500;

    private sealed class Conversation { public readonly List<ChatMessage> Messages = []; public DateTimeOffset Touched; }

    private readonly Dictionary<string, Conversation> _all = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _now;

    public ConversationStore(Func<DateTimeOffset>? clock = null) => _now = clock ?? (() => DateTimeOffset.UtcNow);

    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$")] private static partial Regex SafeId();

    /// <summary>Only ids of a safe shape are accepted; anything else means "no conversation".</summary>
    public static bool IsValidId(string? id) => id is not null && SafeId().IsMatch(id);

    private static string Key(string userId, string conversationId) => userId + "|" + conversationId;

    public IReadOnlyList<ChatMessage> History(string userId, string? conversationId)
    {
        if (!IsValidId(conversationId)) return [];
        lock (_gate) return _all.TryGetValue(Key(userId, conversationId!), out var c) ? [.. c.Messages] : [];
    }

    public void AddTurn(string userId, string? conversationId, string userText, string reply)
    {
        if (!IsValidId(conversationId) || string.IsNullOrWhiteSpace(reply)) return;
        lock (_gate)
        {
            var key = Key(userId, conversationId!);
            if (!_all.TryGetValue(key, out var c)) _all[key] = c = new Conversation();
            c.Messages.Add(new ChatMessage("user", Cut(userText)));
            c.Messages.Add(new ChatMessage("assistant", Cut(reply)));
            while (c.Messages.Count > MaxTurns * 2) c.Messages.RemoveRange(0, 2); // forget the oldest turn
            c.Touched = _now();
            while (_all.Count > MaxConversations) // forget the least recently used conversation
                _all.Remove(_all.MinBy(kv => kv.Value.Touched).Key);
        }
    }

    private static string Cut(string s) => s.Length <= MaxCharsPerMessage ? s : s[..MaxCharsPerMessage];
}
