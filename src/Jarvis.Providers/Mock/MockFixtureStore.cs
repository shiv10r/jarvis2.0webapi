using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Providers.Mock;

/// <summary>
/// Keyed lookup per mock-server.md: exact SHA-256 key file, then match rules in file order, then default.json.
/// Normalized input = last user message, trimmed, whitespace collapsed, lower-cased (invariant), UTF-8.
/// </summary>
public sealed class MockFixtureStore(string modelFixturesRoot)
{
    private static readonly Regex PromptIdPattern = new(@"^[A-Za-z0-9._@-]+$", RegexOptions.Compiled);

    public static string Normalize(string input) =>
        Regex.Replace(input.Trim(), @"\s+", " ").ToLowerInvariant();

    public static string Key(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(input))))[..16];

    public static string InputOf(ProviderRequest request) =>
        request.Messages.LastOrDefault(m => m.Role == "user")?.Content ?? "";

    /// <summary>Returns the fixture's "response" element, or throws mock_fixture_missing (never fails over).</summary>
    public JsonElement Find(ProviderRequest request)
    {
        if (!PromptIdPattern.IsMatch(request.PromptId) || request.PromptId.Contains(".."))
            throw Missing(request.PromptId, "invalid promptId");
        var dir = Path.Combine(modelFixturesRoot, request.PromptId);
        var input = InputOf(request);
        var normalized = Normalize(input);

        var exact = Path.Combine(dir, Key(input) + ".json");
        if (File.Exists(exact)) return Response(exact);

        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                if (Path.GetFileName(file) == "default.json") continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (Matches(doc.RootElement, normalized)) return Response(file);
            }
        }

        var def = Path.Combine(dir, "default.json");
        if (File.Exists(def)) return Response(def);
        throw Missing(request.PromptId, $"no fixture for key {Key(input)}");
    }

    // All strings in inputContains must appear (case-insensitive). A file without "match" never matches here.
    private static bool Matches(JsonElement root, string normalized)
    {
        if (!root.TryGetProperty("match", out var match) || match.ValueKind != JsonValueKind.Object) return false;
        if (!match.TryGetProperty("inputContains", out var needles) || needles.ValueKind != JsonValueKind.Array) return false;
        var any = false;
        foreach (var n in needles.EnumerateArray())
        {
            any = true;
            if (!normalized.Contains(Normalize(n.GetString() ?? ""), StringComparison.Ordinal)) return false;
        }
        return any;
    }

    private static JsonElement Response(string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.GetProperty("response").Clone();
    }

    private static ProviderException Missing(string promptId, string why) =>
        new(ErrorCodes.MockFixtureMissing, $"mock_fixture_missing: {promptId}: {why}", failover: false);
}
