using System.Security.Cryptography;
using System.Text.Json;
using Jarvis.Agent.Policy;

var failed = 0;
void T(string name, Action body)
{
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.Message}"); }
}
static void True(bool v, string what) { if (!v) throw new Exception(what); }
static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();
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

var cfg = PolicyConfig.Parse("""
{"version":"test.1","deletePolicy":"layered","deletePolicies":{"layered":{"single":"tap","bulk":"tap_count"}},
 "approvals":{"tap":{"ttl":120,"rank":1,"remaining":["tap"]},"tap_voice":{"ttl":120,"rank":1,"remaining":["confirm"]},"tap_count":{"ttl":120,"rank":2,"remaining":["tap","count"]},
 "pin":{"ttl":300,"rank":3,"remaining":["pin"]},"pin_second_device":{"ttl":300,"rank":4,"remaining":["pin","second_device"]}}}
""");
var tap = new Proof("tap", "phone", "phone", true);
var pin = new Proof("pin", "desk", "desktop", true);

T("proofs: voice only for tap_voice with the word and confidence; PIN only from a trusted desktop; second device must differ", () =>
{
    var voice = new Proof("voice", "phone", "phone", true, 0.9, true);
    True(ApprovalRules.Remaining(cfg, "tap_voice", [voice], null).Count == 0, "voice refused");
    True(ApprovalRules.Remaining(cfg, "tap", [voice], null).Count > 0, "voice approved a tap");
    True(ApprovalRules.Remaining(cfg, "tap_voice", [voice with { Confidence = 0.8 }], null).Count > 0, "low confidence");
    True(ApprovalRules.Remaining(cfg, "tap_voice", [voice with { ConfirmWord = false }], null).Count > 0, "no confirm word");
    True(ApprovalRules.Remaining(cfg, "tap", [tap with { Trusted = false }], null).Count > 0, "untrusted tap");
    True(ApprovalRules.Remaining(cfg, "tap_count", [tap with { SpokenCount = 11 }], 12).Count > 0, "wrong count");
    True(ApprovalRules.Remaining(cfg, "tap_count", [tap with { SpokenCount = 12 }], 12).Count == 0, "right count");
    True(ApprovalRules.Remaining(cfg, "tap_count", [tap], null).Count > 0, "no dry run count");
    True(ApprovalRules.Remaining(cfg, "pin", [pin with { DeviceKind = "phone" }], null).Count > 0, "pin from a phone");
    True(ApprovalRules.Remaining(cfg, "pin_second_device", [pin, tap with { DeviceId = "desk" }], null).Count > 0, "same device twice");
    True(ApprovalRules.Remaining(cfg, "pin_second_device", [pin, tap], null).Count == 0, "two devices");
    True(ApprovalRules.Remaining(cfg, "nonsense", [tap, pin], null).Count > 0, "unknown kind");
});

using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var now = DateTimeOffset.UnixEpoch.AddYears(56);
var issuer = new GrantIssuer(key, cfg, () => now);
GrantVerifier Verifier(Func<DateTimeOffset>? at = null) => new(key, cfg, at ?? (() => now));
var args1 = J("{\"path\":\"a.txt\"}");
var binding = GrantBinding.For("run_1", "call_1", "fs.delete", args1);
var user = new Decider("user", "usr_owner", true);

T("a grant works once, for exactly that call", () =>
{
    var token = issuer.Issue(binding, "tap", user, [tap]).Token!;
    var v = Verifier();
    True(v.Verify(token, "run_1", "call_1", "fs.delete", J("{ \"path\" : \"a.txt\" }")).Ok, "valid grant refused");
    True(!v.Verify(token, "run_1", "call_1", "fs.delete", args1).Ok, "replay accepted");
});
T("a grant is refused for anything else", () =>
{
    var token = issuer.Issue(binding, "tap", user, [tap]).Token!;
    True(!Verifier().Verify(token, "run_2", "call_1", "fs.delete", args1).Ok, "other run");
    True(!Verifier().Verify(token, "run_1", "call_2", "fs.delete", args1).Ok, "other call");
    True(!Verifier().Verify(token, "run_1", "call_1", "fs.write", args1).Ok, "other tool");
    True(!Verifier().Verify(token, "run_1", "call_1", "fs.delete", J("{\"path\":\"b.txt\"}")).Ok, "changed args");
    True(!Verifier(() => now.AddSeconds(121)).Verify(token, "run_1", "call_1", "fs.delete", args1).Ok, "expired");
    True(!Verifier(() => now.AddSeconds(-120)).Verify(token, "run_1", "call_1", "fs.delete", args1).Ok, "issued in the future");
    True(!Verifier().Verify(token[..^2] + (token[^2] == 'A' ? "BB" : "AA"), "run_1", "call_1", "fs.delete", args1).Ok, "tampered signature");
    True(!Verifier().Verify("x" + token, "run_1", "call_1", "fs.delete", args1).Ok, "tampered body");
    using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    True(!new GrantVerifier(other, cfg, () => now).Verify(token, "run_1", "call_1", "fs.delete", args1).Ok, "other key");
    foreach (var junk in new[] { null, "", ".", "a.b", "a.b.c", new string('a', 5000) }) True(!Verifier().Verify(junk, "run_1", "call_1", "fs.delete", args1).Ok, "junk accepted");
});
T("only a trusted human with complete proofs gets a grant", () =>
{
    True(!issuer.Issue(binding, "tap", new Decider("agent", "usr_owner", true), [tap]).Ok, "agent approved");
    True(!issuer.Issue(binding, "tap", user with { Trusted = false }, [tap]).Ok, "untrusted decider");
    True(!issuer.Issue(binding, "pin", user, [tap]).Ok, "tap satisfied a PIN");
    True(!issuer.Issue(binding, "nonsense", user, [tap]).Ok, "unknown kind");
    var threw = false;
    try { using var weak = ECDsa.Create(ECCurve.NamedCurves.nistP384); _ = new GrantIssuer(weak, cfg); } catch (ArgumentException) { threw = true; }
    True(threw, "a different curve was accepted");
});

Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
return failed == 0 ? 0 : 1;
