using Jarvis.Api.Services;
using Microsoft.Extensions.Configuration;

namespace Jarvis.Api.Tests;

/// <summary>The grant minted on approval is signed and bound to the tool and arguments; the driver checks it before a tool runs.</summary>
internal static class GrantVerifyTests
{
    private static ApprovalRecord Open(ApprovalStore s, string tool, string args) =>
        s.Create("run_1", "tc_1", "T2", "Allow?", "Allow?", new Dictionary<string, object?> { ["tool"] = tool, ["args"] = args }, TimeSpan.FromMinutes(2));

    public static Task Run()
    {
        var store = new ApprovalStore(new ConfigurationBuilder().Build());

        var a = Open(store, "fs.write", "{\"path\":\"a.txt\",\"content\":\"hi\"}");
        Check.True(!store.VerifyGrant(a.Id, "fs.write", "{\"path\":\"a.txt\",\"content\":\"hi\"}"), "no grant minted yet means no run");
        var g = store.MintGrant(a, "laptop1");
        Check.True(g.Token.Contains('.'), "the grant is a signed token, not a random string");
        Check.True(store.VerifyGrant(a.Id, "fs.write", "{\"content\":\"hi\",\"path\":\"a.txt\"}"), "same tool and arguments (any key order) verify");
        Check.True(!store.VerifyGrant(a.Id, "fs.write", "{\"path\":\"a.txt\",\"content\":\"hi\"}"), "a grant works once");

        var b = Open(store, "fs.write", "{\"path\":\"a.txt\",\"content\":\"hi\"}");
        store.MintGrant(b, "laptop1");
        Check.True(!store.VerifyGrant(b.Id, "fs.write", "{\"path\":\"other.txt\",\"content\":\"hi\"}"), "different arguments are refused");

        var c = Open(store, "fs.write", "{\"path\":\"a.txt\"}");
        store.MintGrant(c, "laptop1");
        Check.True(!store.VerifyGrant(c.Id, "fs.delete", "{\"path\":\"a.txt\"}"), "a different tool is refused");
        Check.True(!store.VerifyGrant("apr_unknown", "fs.write", "{}"), "an unknown approval is refused");
        return Task.CompletedTask;
    }
}
