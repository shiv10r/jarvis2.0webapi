using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Grants;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Tests for signed single-use grants. Returns the number of failures.</summary>
internal static class GrantTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS grants: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL grants: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        void Is(GrantResult want, GrantResult got) { if (want != got) throw new Exception($"want {want}, got {got}"); }

        var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        var h = ArgsHash.Of(JsonDocument.Parse("""{"path":"a.txt","b":1}""").RootElement);
        GrantClaims Claims(string id = "g1", DateTimeOffset? exp = null) => new(id, "apr_1", "fs.delete", h, "dev_a", exp ?? now.AddMinutes(2));

        await T("a valid grant verifies once", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore();
            var token = s.Mint(Claims());
            Is(GrantResult.Valid, s.Verify(token, "fs.delete", h, "dev_a", now, store));
            await Task.CompletedTask;
        });
        await T("replay: the same grant a second time is refused", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore(); var token = s.Mint(Claims());
            s.Verify(token, "fs.delete", h, "dev_a", now, store);
            Is(GrantResult.AlreadyUsed, s.Verify(token, "fs.delete", h, "dev_a", now, store));
            await Task.CompletedTask;
        });
        await T("concurrent use: exactly one of 50 parallel verifies wins", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore(); var token = s.Mint(Claims());
            var wins = 0;
            await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => { if (s.Verify(token, "fs.delete", h, "dev_a", now, store) == GrantResult.Valid) Interlocked.Increment(ref wins); })));
            True(wins == 1, $"wins {wins}");
        });
        await T("expired grant is refused and stays unused", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore(); var token = s.Mint(Claims(exp: now.AddSeconds(30)));
            Is(GrantResult.Expired, s.Verify(token, "fs.delete", h, "dev_a", now.AddSeconds(31), store));
            await Task.CompletedTask;
        });
        await T("wrong tool, arguments or device are refused and do not burn the grant", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore(); var token = s.Mint(Claims());
            Is(GrantResult.WrongTool, s.Verify(token, "shell.run", h, "dev_a", now, store));
            Is(GrantResult.WrongArgs, s.Verify(token, "fs.delete", "00", "dev_a", now, store));
            Is(GrantResult.WrongDevice, s.Verify(token, "fs.delete", h, "dev_b", now, store));
            Is(GrantResult.Valid, s.Verify(token, "fs.delete", h, "dev_a", now, store)); // still usable by the right caller
            await Task.CompletedTask;
        });
        await T("tampered payload or signature is refused", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore(); var token = s.Mint(Claims());
            var parts = token.Split('.');
            var other = s.Mint(Claims("g2") with { Tool = "shell.run" }).Split('.');
            Is(GrantResult.BadSignature, s.Verify(other[0] + "." + parts[1], "shell.run", h, "dev_a", now, store));
            var flipped = parts[1][..^2] + (parts[1][^2] == 'A' ? "B" : "A") + parts[1][^1];
            Is(GrantResult.BadSignature, s.Verify(parts[0] + "." + flipped, "fs.delete", h, "dev_a", now, store));
            await Task.CompletedTask;
        });
        await T("a grant signed by another key is refused", async () =>
        {
            var mine = GrantSigner.Create(); var attacker = GrantSigner.Create();
            Is(GrantResult.BadSignature, mine.Verify(attacker.Mint(Claims()), "fs.delete", h, "dev_a", now, new InMemoryGrantStore()));
            await Task.CompletedTask;
        });
        await T("verify-only signer (the runner) checks grants but cannot mint", async () =>
        {
            var api = GrantSigner.Create(); var runner = GrantSigner.FromPublicKey(api.ExportPublicKey());
            Is(GrantResult.Valid, runner.Verify(api.Mint(Claims()), "fs.delete", h, "dev_a", now, new InMemoryGrantStore()));
            try { runner.Mint(Claims()); throw new Exception("runner minted a grant"); } catch (InvalidOperationException) { }
            await Task.CompletedTask;
        });
        await T("malformed tokens never throw", async () =>
        {
            var s = GrantSigner.Create(); var store = new InMemoryGrantStore();
            foreach (var bad in new[] { "", "x", "a.b.c", "!!!.???", ".", new string('a', 5000), "e30.AAAA" })
                True(s.Verify(bad, "fs.delete", h, "dev_a", now, store) is GrantResult.Malformed or GrantResult.BadSignature, $"'{(bad.Length > 12 ? bad[..12] : bad)}'");
            await Task.CompletedTask;
        });
        await T("argument hash is canonical: key order and spacing do not matter, values do", async () =>
        {
            string H(string j) => ArgsHash.Of(JsonDocument.Parse(j).RootElement);
            True(H("""{"a":1,"b":[1,2]}""") == H("""{ "b": [1, 2], "a": 1 }"""), "same content, different order");
            True(H("""{"a":1}""") != H("""{"a":2}"""), "different value");
            True(H("""{"a":{"x":1,"y":2}}""") == H("""{"a":{"y":2,"x":1}}"""), "nested order");
            await Task.CompletedTask;
        });

        return failed;
    }
}
