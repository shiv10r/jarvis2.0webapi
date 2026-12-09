using System.Text.Json;
using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;

namespace Jarvis.Agent.Tests;

static class PrimitiveTests
{
    public static void Run()
    {
        var lim = new LimitsConfig();

        T("relative paths: ordinary ones pass", () =>
        {
            foreach (var p in new[] { "a.txt", "src/app/main.ts", "src\\app\\main.ts", "docs/", ".github/x.yml", "a b/c d.md" })
                True(TextNorm.CheckRelativePath(p, lim) is null, p + " -> " + TextNorm.CheckRelativePath(p, lim));
        });
        T("relative paths: every escape and alias is refused", () =>
        {
            foreach (var p in new[] { "", "..", "../x", "a/../x", "a\\..\\x", "/etc/passwd", "\\windows", "C:/x", "c:x", "~/x", "file.txt:stream", "a//b",
                "con", "CON.txt", "dir/lpt1.log", "PROGRA~1/x", "a /b", "a./b", " a", "x%2e%2e", "*.txt", "a?b", "a|b", "a<b", "a\"b", "a\u0000b", "a\u202Eb", "a\u200Bb",
                "\uFF0E\uFF0E/x", "caf\u00e9", "a\tb", "a\nb" })
                True(TextNorm.CheckRelativePath(p, lim) is not null, "accepted: " + JsonSerializer.Serialize(p));
        });
        T("host paths: absolute only, no UNC, streams or traversal", () =>
        {
            foreach (var ok in new[] { "C:/Users/me/file.txt", "C:\\temp\\a", "/home/me/a" }) True(TextNorm.CheckHostPath(ok, lim) is null, ok);
            foreach (var bad in new[] { "relative/x", "//server/share", "\\\\server\\share", "\\\\?\\C:\\x", "C:x", "C:/a/../b", "C:/a/file:ads", "C:/PROGRA~1", "C:/nul" })
                True(TextNorm.CheckHostPath(bad, lim) is not null, "accepted: " + bad);
        });
        T("soft paths fold dots, slashes, case and trailing dots so patterns cannot be dodged", () =>
        {
            foreach (var (raw, want) in new[] { ("A\\B\\..\\Policy.JSON", "a/policy.json"), ("./x/./y.", "x/y"), ("../../.env", ".env"), ("po\u200Blicy.json", "policy.json") })
                True(TextNorm.SoftPath(raw) == want, raw + " -> " + TextNorm.SoftPath(raw));
        });
        T("urls: https on the allow-list only", () =>
        {
            var allowed = new[] { "example.com" };
            foreach (var ok in new[] { "https://example.com/a?b=1", "https://api.example.com/x" }) True(TextNorm.CheckUrl(ok, allowed) is null, ok);
            foreach (var bad in new[] { "http://example.com", "https://example.com.evil.net", "https://evilexample.com", "https://user@example.com", "https://example.com:8443",
                "https://127.0.0.1/", "https://2130706433/", "https://[::1]/", "https://localhost/", "https://printer.local/", "https://example.com./", "https://exa mple.com",
                "https://evil.net\\@example.com", "https://evil.net/?https://example.com", "file:///c:/x", "https://\u0435xample.com", "//example.com" })
                True(TextNorm.CheckUrl(bad, allowed) is not null, "accepted: " + bad);
        });
        T("git refs", () =>
        {
            foreach (var ok in new[] { "main", "jarvis/fix-1", "HEAD~2", "v1.0^" }) True(TextNorm.CheckRef(ok) is null, ok);
            foreach (var bad in new[] { "-rf", "a..b", "a//b", "a/", "x.lock", "a b", "a;rm", "" }) True(TextNorm.CheckRef(bad) is not null, "accepted: " + bad);
        });
        T("canonical JSON ignores key order and spacing but not values; duplicate keys are refused", () =>
        {
            True(CanonicalJson.Sha256Hex(J("{\"a\":1,\"b\":[true,null]}")) == CanonicalJson.Sha256Hex(J("{ \"b\" : [true, null], \"a\" : 1 }")), "order");
            True(CanonicalJson.Sha256Hex(J("{\"a\":1}")) != CanonicalJson.Sha256Hex(J("{\"a\":2}")) && CanonicalJson.Sha256Hex(J("{\"a\":1}")) != CanonicalJson.Sha256Hex(J("{\"a\":\"1\"}")), "values");
            True(CanonicalJson.Sha256Hex(J("{\"a\":9007199254740993}")) != CanonicalJson.Sha256Hex(J("{\"a\":9007199254740992}")), "large integers collapsed");
            var threw = false;
            try { CanonicalJson.Serialize(J("{\"a\":1,\"a\":2}")); } catch (InvalidDataException) { threw = true; }
            True(threw, "duplicate key accepted");
        });
    }
}
