using System.Text.Json.Nodes;
using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;
using static Jarvis.Agent.Tests.Req;

namespace Jarvis.Agent.Tests;

/// <summary>The loader fails closed: a damaged or loosened policy file must not load.</summary>
static class LoaderTests
{
    static void Refused(string what, string json)
    {
        try { PolicyConfig.Parse(json); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or ArgumentException) { return; }
        throw new Exception("loaded: " + what);
    }
    static void Refused(string what, Action<JsonObject> edit) => Refused(what, Mutated(edit));
    static JsonObject O(JsonNode? n) => n!.AsObject();

    public static void Run()
    {
        T("loader: an unedited round trip still loads", () => PolicyConfig.Parse(Mutated(_ => { })));
        T("loader: every section is required", () =>
        {
            foreach (var key in new[] { "version", "deletePolicy", "modes", "devices", "handsFree", "approvals", "tierRules", "levelRules", "deletePolicies", "limits",
                "domains", "protectedBranches", "allowedBinaries", "hostAllowedCommands", "blockedCommands", "blockedArgs", "selfModifyPaths", "selfModifyCommands",
                "secretPaths", "secretSamples", "passwordStorePaths", "types", "tools" })
                Refused("without " + key, n => n.Remove(key));
            foreach (var key in new[] { "modes", "devices", "tools", "protectedBranches", "blockedCommands", "selfModifyPaths", "secretPaths", "secretSamples" })
                Refused("empty " + key, n => n[key] = n[key] is JsonArray ? new JsonArray() : new JsonObject());
        });
        T("loader: every mode, kind, tier, level, delete policy and limit is required", () =>
        {
            foreach (var (section, key) in new[] { ("modes", "demo"), ("devices", "phone"), ("approvals", "pin"), ("tierRules", "T3"), ("levelRules", "A3"),
                ("deletePolicies", "strict"), ("limits", "sendsPerHour"), ("limits", "destructivePer5m") })
                Refused($"without {section}.{key}", n => O(n[section]).Remove(key));
        });
        T("loader: typos, duplicate keys and bad values are refused", () =>
        {
            Refused("unknown deletePolicy", n => n["deletePolicy"] = "yolo");
            Refused("unknown top key", n => n["blockedComands"] = new JsonArray());
            Refused("unknown tool field", n => O(O(n["tools"])["fs.write"])["write"] = true);
            Refused("bad mode tier", n => O(O(n["modes"])["code"])["maxTier"] = "T9");
            Refused("bad rule value", n => O(n["tierRules"])["T2"] = "alow");
            Refused("bad regex", n => O(n["blockedCommands"]![0])["re"] = "(");
            Refused("empty regex matches everything", n => O(n["secretPaths"]![0])["re"] = "");
            Refused("arg not in schema", n => O(O(n["tools"])["fs.read"])["pathArgs"] = new JsonArray("file"));
            Refused("bad command mode", n => O(O(n["tools"])["host.exec"])["commandMode"] = "hosT");
            Refused("commands without a mode", n => O(O(n["tools"])["shell.run"]).Remove("commandMode"));
            Refused("escalation on a missing arg", n => O(O(n["tools"])["shell.run"])["escalate"] = new JsonObject { ["net"] = new JsonObject { ["tier"] = "T2" } });
            Refused("sample no pattern catches", n => n["secretSamples"]!.AsArray().Add("readme.md"));
            Refused("secret pattern without a sample", n => n["secretPaths"]!.AsArray().Add(new JsonObject { ["rule"] = "blocked.secret_file", ["re"] = "[.]vault$" }));
            Refused("extra command args without a command", n => O(O(n["tools"])["fs.read"])["commandExtraArgs"] = new JsonArray("path"));
            Refused("duplicate key", File.ReadAllText(PolicyPath).Replace("\"deletePolicy\": \"layered\",", "\"deletePolicy\": \"strict\", \"deletePolicy\": \"layered\","));
            Refused("not json", "{");
            Refused("null", "null");
        });
        T("loader: the contract's hard rules cannot be loosened from the file", () =>
        {
            Refused("A2 automatic", n => O(n["levelRules"])["A2"] = "allow");
            Refused("A2 by voice", n => O(n["levelRules"])["A2"] = "tap_voice");
            Refused("A3 executed", n => O(n["levelRules"])["A3"] = "tap");
            Refused("T3 without PIN", n => O(n["tierRules"])["T3"] = "tap");
            Refused("T2 automatic", n => O(n["tierRules"])["T2"] = "allow");
            Refused("delete by voice", n => O(O(n["deletePolicies"])["layered"])["single"] = "tap_voice");
            Refused("delete automatic", n => O(O(n["deletePolicies"])["simple"])["bulk"] = "allow");
            Refused("voice outranks tap", n => O(O(n["approvals"])["tap_voice"])["rank"] = 9);
            Refused("TTL above the grant lifetime", n => O(O(n["approvals"])["pin"])["ttl"] = 3600);
            Refused("main unprotected", n => n["protectedBranches"] = new JsonArray("master"));
        });
        T("the blocked list in the file catches git push --force", () =>
            True(Config.Value.BlockedCommands.Any(p => p.Rule == "blocked.git_history" && p.Compiled!.IsMatch("git push --force")), "no pattern"));
    }
}
