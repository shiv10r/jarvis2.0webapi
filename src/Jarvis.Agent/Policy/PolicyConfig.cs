using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

public sealed class ModeRule
{
    public string MaxTier { get; set; } = "none";
    public string MaxLevel { get; set; } = "none";
    public bool Demo { get; set; }
    public bool Reserved { get; set; }
    public string? RequiresRole { get; set; }
    public bool RequiresTrustedDesktop { get; set; }
}
public sealed class DeviceRule { public string MaxTier { get; set; } = "T0"; public string MaxLevel { get; set; } = "A0"; }
public sealed class HandsFreeRule { public List<string> Views { get; set; } = new(); public string MaxTier { get; set; } = "T1"; public string MaxLevel { get; set; } = "A1"; }
public sealed class ApprovalKindRule
{
    public int Ttl { get; set; }
    public int Rank { get; set; }
    public List<string> Devices { get; set; } = new();
    public List<string> Remaining { get; set; } = new();
}
public sealed class DeleteRule { public string Single { get; set; } = "deny"; public string Bulk { get; set; } = "deny"; }
public sealed class PatternRule
{
    public string Re { get; set; } = "";
    public string Rule { get; set; } = "";
    public List<string>? Tools { get; set; }
    public Regex? Compiled { get; set; }
}
public sealed class Escalation { public string? Tier { get; set; } public string? Level { get; set; } }

public sealed class ToolDef
{
    public string Tier { get; set; } = "T0";
    public string? Level { get; set; }
    public string? CapLevel { get; set; }          // level used for the mode cap (handoff tools)
    public bool Destructive { get; set; }
    public bool Mock { get; set; }                 // allowed in demo mode
    public bool Handoff { get; set; }              // A3 tool that executes nothing
    public bool Writes { get; set; }               // path args are write targets
    public Dictionary<string, string> Args { get; set; } = new();
    public List<string> PathArgs { get; set; } = new();
    public List<string> HostPathArgs { get; set; } = new();
    public List<string> GlobArgs { get; set; } = new();
    public List<string> RefArgs { get; set; } = new();
    public List<string> UrlArgs { get; set; } = new();
    public string? Domains { get; set; }           // "web" | "runner"
    public List<string> CommandArgs { get; set; } = new();
    public string? CommandMode { get; set; }       // "sandbox" | "host"
    public string? BranchArg { get; set; }         // arg holding the branch to push
    public Dictionary<string, Escalation> Escalate { get; set; } = new();
    public ArgSpec.ObjectSpec? Schema { get; set; }
}

public sealed class LimitsConfig
{
    public int MaxArgsChars { get; set; } = 1_000_000;
    public int MaxStringChars { get; set; } = 1000;
    public int MaxPathSegments { get; set; } = 40;
    public bool AllowNonAsciiPaths { get; set; }
    public int BulkDeleteThreshold { get; set; } = 10;
    public int DestructivePer5m { get; set; } = 1;
    public int MaxLiveGrants { get; set; } = 1;
    public int SendsPerHour { get; set; } = 10;
    public int AnomalySends { get; set; } = 5;
    public double AnomalyBudgetFraction { get; set; } = 0.8;
    public int MaxAgentDepth { get; set; } = 2;
    public int RegexTimeoutMs { get; set; } = 100;
    public double MinVoiceConfidence { get; set; } = 0.85;
    public int MaxGrantTokenChars { get; set; } = 2048;
}
public sealed class DomainConfig
{
    public List<string> Global { get; set; } = new();
    public List<string> Runner { get; set; } = new();
    public Dictionary<string, List<string>> ByService { get; set; } = new();
}

public sealed class PolicyConfig
{
    public string Version { get; set; } = "";
    public string DeletePolicy { get; set; } = "layered";
    public Dictionary<string, ModeRule> Modes { get; set; } = new();
    public Dictionary<string, DeviceRule> Devices { get; set; } = new();
    public HandsFreeRule HandsFree { get; set; } = new();
    public Dictionary<string, ApprovalKindRule> Approvals { get; set; } = new();
    public Dictionary<string, string> TierRules { get; set; } = new();
    public Dictionary<string, string> LevelRules { get; set; } = new();
    public Dictionary<string, DeleteRule> DeletePolicies { get; set; } = new();
    public LimitsConfig Limits { get; set; } = new();
    public DomainConfig Domains { get; set; } = new();
    public List<string> ProtectedBranches { get; set; } = new();
    public List<string> AllowedBinaries { get; set; } = new();
    public List<string> HostAllowedCommands { get; set; } = new();
    public List<PatternRule> BlockedCommands { get; set; } = new();
    public List<PatternRule> BlockedArgs { get; set; } = new();
    public List<PatternRule> SelfModifyPaths { get; set; } = new();
    public List<PatternRule> SelfModifyCommands { get; set; } = new();
    public List<PatternRule> SecretPaths { get; set; } = new();
    public List<PatternRule> PasswordStorePaths { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> Types { get; set; } = new();
    public Dictionary<string, ToolDef> Tools { get; set; } = new();
    public string Sha256 { get; private set; } = "";

    static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32,
    };

    public static PolicyConfig LoadFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>Parses and validates. Throws on any problem: the host must refuse to start (fail closed).</summary>
    public static PolicyConfig Parse(string json)
    {
        var c = JsonSerializer.Deserialize<PolicyConfig>(json, Opts) ?? throw new InvalidDataException("empty policy");
        c.Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
        c.Validate();
        return c;
    }

    void Validate()
    {
        if (string.IsNullOrWhiteSpace(Version)) throw new InvalidDataException("version missing");
        if (!DeletePolicies.ContainsKey(DeletePolicy)) throw new InvalidDataException("deletePolicy unknown");
        foreach (var (name, m) in Modes)
        {
            Ranks.Tier(m.MaxTier); Ranks.Level(m.MaxLevel);
            if (name != name.ToLowerInvariant()) throw new InvalidDataException("mode name");
        }
        foreach (var d in Devices.Values) { Ranks.Tier(d.MaxTier); Ranks.Level(d.MaxLevel); }
        Ranks.Tier(HandsFree.MaxTier); Ranks.Level(HandsFree.MaxLevel);
        foreach (var k in Approvals)
            if (k.Value.Ttl <= 0 || k.Value.Remaining.Count == 0) throw new InvalidDataException("approval " + k.Key);
        foreach (var v in TierRules.Values.Concat(LevelRules.Values).Concat(DeletePolicies.Values.SelectMany(d => new[] { d.Single, d.Bulk })))
            if (v != "allow" && v != "deny" && !Approvals.ContainsKey(v)) throw new InvalidDataException("rule value " + v);
        var to = TimeSpan.FromMilliseconds(Limits.RegexTimeoutMs);
        foreach (var p in new[] { BlockedCommands, BlockedArgs, SelfModifyPaths, SelfModifyCommands, SecretPaths, PasswordStorePaths }.SelectMany(l => l))
            p.Compiled = new Regex(p.Re, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, to);
        foreach (var (name, t) in Tools)
        {
            Ranks.Tier(t.Tier);
            if (t.Level != null) Ranks.Level(t.Level);
            t.Schema = ArgSpec.ParseObject(t.Args, Types, Limits);
            foreach (var a in t.PathArgs.Concat(t.HostPathArgs).Concat(t.GlobArgs).Concat(t.RefArgs).Concat(t.UrlArgs).Concat(t.CommandArgs))
                if (!t.Args.ContainsKey(a)) throw new InvalidDataException($"{name}: arg {a} not in schema");
        }
    }
}

public static class Ranks
{
    public static int Tier(string? t) => t switch { "none" => -1, "T0" => 0, "T1" => 1, "T2" => 2, "T3" => 3, _ => throw new InvalidDataException("tier " + t) };
    public static int Level(string? l) => l switch { null => -1, "none" => -1, "A0" => 0, "A1" => 1, "A2" => 2, "A3" => 3, _ => throw new InvalidDataException("level " + l) };
    public static string TierName(int r) => r < 0 ? "none" : "T" + r;
    public static string LevelName(int r) => r < 0 ? "none" : "A" + r;
}
