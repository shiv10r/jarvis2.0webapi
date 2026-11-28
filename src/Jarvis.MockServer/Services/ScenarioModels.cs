using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jarvis.MockServer.Services;

public sealed class ScenarioFile
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int ContractVersion { get; set; }
    public MatchRule? Match { get; set; }
    public ScenarioRequest Request { get; set; } = new();
    public ScenarioResponse Response { get; set; } = new();
    public List<TimelineStep> Timeline { get; set; } = [];
    public Dictionary<string, List<TimelineStep>> Branches { get; set; } = [];
    public List<AlternateResponse>? AlternateResponses { get; set; }
}

public sealed class MatchRule
{
    public List<string>? TextContains { get; set; }
}

public sealed class ScenarioRequest
{
    public string Method { get; set; } = "GET";
    public string Path { get; set; } = "/";
    public Dictionary<string, string>? Headers { get; set; }
    public JsonElement? Body { get; set; }
}

public sealed class ScenarioResponse
{
    public int Status { get; set; } = 200;
    public int? ResponseDelayMs { get; set; }
    public JsonElement? Body { get; set; }
}

public sealed class AlternateResponse
{
    public AlternateWhen When { get; set; } = new();
    public ScenarioResponse Response { get; set; } = new();
}

public sealed class AlternateWhen
{
    public Dictionary<string, string>? Headers { get; set; }
}

public sealed class TimelineStep
{
    public int? AfterMs { get; set; }
    public ScenarioEvent? Event { get; set; }
    public string? WaitFor { get; set; }
    public string? ApprovalId { get; set; }
    public string? OnApprove { get; set; }
    public string? OnDeny { get; set; }
    public string? OnStop { get; set; }
    public int? OnTimeoutMs { get; set; }
    public string? OnTimeout { get; set; }
    public List<DecisionReject>? Rejects { get; set; }
    public ClientDrop? ClientDrop { get; set; }
}

public sealed class ScenarioEvent
{
    public string Type { get; set; } = "";
    public JsonElement Data { get; set; }
}

public sealed class DecisionReject
{
    public RejectWhen When { get; set; } = new();
    public int Status { get; set; } = 422;
    public string Code { get; set; } = "rejected";
}

public sealed class RejectWhen
{
    public JsonElement? SpokenCount { get; set; }
    public string? DeviceKind { get; set; }
    public string? Pin { get; set; }
}

public sealed class ClientDrop
{
    public int AfterSeq { get; set; }
    public int ReconnectAfterMs { get; set; }
    public JoinRunSpec? JoinRun { get; set; }
}

public sealed class JoinRunSpec
{
    public int AfterSeq { get; set; }
}
