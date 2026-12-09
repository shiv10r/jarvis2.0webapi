using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    [JsonIgnore] public Regex? Compiled { get; set; }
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
    public List<string> CommandExtraArgs { get; set; } = new();   // appended to the command by the runner
    public string? CommandMode { get; set; }       // "sandbox" | "host"
    public string? BranchArg { get; set; }         // arg holding the branch to push
    public Dictionary<string, Escalation> Escalate { get; set; } = new();
    [JsonIgnore] public ArgSpec.ObjectSpec? Schema { get; set; }
}

public sealed class LimitsConfig
{
    [JsonRequired] public int MaxArgsChars { get; set; } = 1_000_000;
    [JsonRequired] public int MaxStringChars { get; set; } = 1000;
    [JsonRequired] public int MaxPathSegments { get; set; } = 40;
    [JsonRequired] public bool AllowNonAsciiPaths { get; set; }
    [JsonRequired] public int BulkDeleteThreshold { get; set; } = 10;
    [JsonRequired] public int DestructivePer5m { get; set; } = 1;
    [JsonRequired] public int MaxLiveGrants { get; set; } = 1;
    [JsonRequired] public int SendsPerHour { get; set; } = 10;
    [JsonRequired] public int AnomalySends { get; set; } = 5;
    [JsonRequired] public int AnomalyDeletes { get; set; } = 3;
    [JsonRequired] public double AnomalyBudgetFraction { get; set; } = 0.8;
    [JsonRequired] public int MaxAgentDepth { get; set; } = 2;
    [JsonRequired] public int MaxRunningChildren { get; set; } = 4;
    [JsonRequired] public int RegexTimeoutMs { get; set; } = 100;
    [JsonRequired] public double MinVoiceConfidence { get; set; } = 0.85;
    [JsonRequired] public int MaxGrantTokenChars { get; set; } = 2048;
}
public sealed class DomainConfig
{
    public List<string> Global { get; set; } = new();
    public List<string> Runner { get; set; } = new();
    public Dictionary<string, List<string>> ByService { get; set; } = new();
}

public sealed partial class PolicyConfig
{
    [JsonRequired] public string Version { get; set; } = "";
    [JsonRequired] public string DeletePolicy { get; set; } = "";
    [JsonRequired] public Dictionary<string, ModeRule> Modes { get; set; } = new();
    [JsonRequired] public Dictionary<string, DeviceRule> Devices { get; set; } = new();
    [JsonRequired] public HandsFreeRule HandsFree { get; set; } = new();
    [JsonRequired] public Dictionary<string, ApprovalKindRule> Approvals { get; set; } = new();
    [JsonRequired] public Dictionary<string, string> TierRules { get; set; } = new();
    [JsonRequired] public Dictionary<string, string> LevelRules { get; set; } = new();
    [JsonRequired] public Dictionary<string, DeleteRule> DeletePolicies { get; set; } = new();
    [JsonRequired] public LimitsConfig Limits { get; set; } = new();
    [JsonRequired] public DomainConfig Domains { get; set; } = new();
    [JsonRequired] public List<string> ProtectedBranches { get; set; } = new();
    [JsonRequired] public List<string> AllowedBinaries { get; set; } = new();
    [JsonRequired] public List<string> HostAllowedCommands { get; set; } = new();
    [JsonRequired] public List<PatternRule> BlockedCommands { get; set; } = new();
    [JsonRequired] public List<PatternRule> BlockedArgs { get; set; } = new();
    [JsonRequired] public List<PatternRule> SelfModifyPaths { get; set; } = new();
    [JsonRequired] public List<PatternRule> SelfModifyCommands { get; set; } = new();
    [JsonRequired] public List<PatternRule> SecretPaths { get; set; } = new();
    // One or more example names per secret pattern; a wildcard in a command is refused if it could match one.
    [JsonRequired] public List<string> SecretSamples { get; set; } = new();
    [JsonRequired] public List<PatternRule> PasswordStorePaths { get; set; } = new();
    [JsonRequired] public Dictionary<string, Dictionary<string, string>> Types { get; set; } = new();
    [JsonRequired] public Dictionary<string, ToolDef> Tools { get; set; } = new();
    public string Sha256 { get; private set; } = "";

    static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32,
        // A misspelled or repeated key must not silently drop a block list.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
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
}

public static class Ranks
{
    public static int Tier(string? t) => t switch { "none" => -1, "T0" => 0, "T1" => 1, "T2" => 2, "T3" => 3, _ => throw new InvalidDataException("tier " + t) };
    public static int Level(string? l) => l switch { null => -1, "none" => -1, "A0" => 0, "A1" => 1, "A2" => 2, "A3" => 3, _ => throw new InvalidDataException("level " + l) };
    public static string TierName(int r) => r < 0 ? "none" : "T" + r;
    public static string LevelName(int r) => r < 0 ? "none" : "A" + r;
}
