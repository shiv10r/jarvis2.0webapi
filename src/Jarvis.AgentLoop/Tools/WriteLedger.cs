using System.Security.Cryptography;
using System.Text.Json;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// What Jarvis last wrote, by fingerprint. A page Jarvis made in an earlier conversation can be updated without asking, but only while it
/// still holds exactly what Jarvis wrote: anything the person edited since is theirs, and overwriting it asks. Only fingerprints are kept.
/// </summary>
public sealed class WriteLedger(string? folder = null, int maxEntries = 5000)
{
    private readonly object _gate = new();
    private Dictionary<string, string>? _hashes; // insertion order = age
    private readonly List<string> _order = [];

    private static string Key(string root, string relative) => (root.TrimEnd('\\', '/') + "|" + relative.Replace('\\', '/')).ToLowerInvariant();
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private string? FilePath => string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, "written-files.json"); // blank setting = memory only

    public void Record(string root, string relative, byte[] bytes)
    {
        lock (_gate)
        {
            var map = Load();
            var key = Key(root, relative);
            if (!map.ContainsKey(key)) _order.Add(key);
            map[key] = Hash(bytes);
            while (_order.Count > maxEntries) { map.Remove(_order[0]); _order.RemoveAt(0); }
            Save(map);
        }
    }

    public bool Unchanged(string root, string relative, byte[] current)
    {
        lock (_gate) return Load().TryGetValue(Key(root, relative), out var known) && known == Hash(current);
    }

    private Dictionary<string, string> Load()
    {
        if (_hashes is not null) return _hashes;
        _hashes = new(StringComparer.Ordinal);
        if (FilePath is { } path && File.Exists(path))
        {
            try
            {
                foreach (var (k, v) in JsonSerializer.Deserialize<List<KeyValuePair<string, string>>>(File.ReadAllText(path)) ?? [])
                    if (_hashes.TryAdd(k, v)) _order.Add(k);
            }
            catch (JsonException) { _hashes.Clear(); _order.Clear(); } // a damaged file is trusted for nothing
        }
        return _hashes;
    }

    private void Save(Dictionary<string, string> map)
    {
        if (FilePath is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_order.Where(map.ContainsKey).Select(k => new KeyValuePair<string, string>(k, map[k]))));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { /* the in-memory copy still works for this run */ }
    }
}
