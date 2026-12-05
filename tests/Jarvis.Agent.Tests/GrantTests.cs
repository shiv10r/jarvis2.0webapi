using System.Security.Cryptography;
using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;

namespace Jarvis.Agent.Tests;

static class GrantTests
{
    public static void Run()
    {
        var cfg = Config.Value;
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
    }
}
