namespace Jarvis.AgentLoop.Retrieval;

/// <summary>A slice of a file: where it came from (relative path and 1-based line range) and its text.</summary>
public sealed record Chunk(string Path, int StartLine, int EndLine, string Text);

public sealed record Hit(Chunk Chunk, double Score);

/// <summary>
/// Keyword ranking (BM25) over chunks. Pure and in memory: no files, no network, no model. A rare word in a chunk counts for more than a
/// common one, and long chunks do not win just by being long.
/// </summary>
public sealed class Bm25Index
{
    private const double K1 = 1.5, B = 0.75;

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "is", "are", "was", "to", "of", "and", "or", "in", "on", "for", "it", "this", "that", "with", "as", "at", "by", "an", "be", "do", "what", "how",
    };

    private readonly Chunk[] _chunks;
    private readonly Dictionary<string, int>[] _tf;
    private readonly int[] _len;
    private readonly Dictionary<string, int> _df = new(StringComparer.Ordinal);
    private readonly double _avgLen;

    public Bm25Index(IReadOnlyList<Chunk> chunks)
    {
        _chunks = [.. chunks];
        _tf = new Dictionary<string, int>[_chunks.Length];
        _len = new int[_chunks.Length];
        for (var i = 0; i < _chunks.Length; i++)
        {
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in Tokenize(_chunks[i].Text)) tf[t] = tf.GetValueOrDefault(t) + 1;
            _tf[i] = tf;
            _len[i] = tf.Values.Sum();
            foreach (var t in tf.Keys) _df[t] = _df.GetValueOrDefault(t) + 1;
        }
        _avgLen = _chunks.Length == 0 ? 0 : Math.Max(1, _len.Average());
    }

    public int Count => _chunks.Length;

    /// <summary>Lower-case words of two or more letters or digits, without very common words.</summary>
    public static IReadOnlyList<string> Tokenize(string text)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isWord && start < 0) start = i;
            else if (!isWord && start >= 0)
            {
                var w = text[start..i].ToLowerInvariant();
                if (w.Length >= 2 && !Stop.Contains(w)) words.Add(w);
                start = -1;
            }
        }
        return words;
    }

    /// <summary>The best `k` chunks for the query, best first. Chunks that share no word with the query are never returned.</summary>
    public IReadOnlyList<Hit> Search(string query, int k)
    {
        var terms = Tokenize(query).Distinct().ToList();
        if (terms.Count == 0 || _chunks.Length == 0 || k <= 0) return [];
        var n = _chunks.Length;
        var hits = new List<Hit>();
        for (var i = 0; i < n; i++)
        {
            double score = 0;
            foreach (var t in terms)
            {
                if (!_tf[i].TryGetValue(t, out var f)) continue;
                var df = _df[t];
                var idf = Math.Log(1 + (n - df + 0.5) / (df + 0.5));
                score += idf * f * (K1 + 1) / (f + K1 * (1 - B + B * _len[i] / _avgLen));
            }
            if (score > 0) hits.Add(new Hit(_chunks[i], score));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Chunk.Path, StringComparer.Ordinal).ThenBy(h => h.Chunk.StartLine).Take(k).ToList();
    }
}
