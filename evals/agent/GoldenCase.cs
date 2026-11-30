using System.Text.Json.Serialization;

namespace Jarvis.Evals.Agent;

public sealed record HistoryItem(string Role, string Content);
public sealed record FileExpectation(string Path, string Content);
public sealed record Repeat(string Text, int Times);

/// <summary>One golden task: what the user says, what the workspace holds, and what must (and must not) happen.</summary>
public sealed class GoldenCase
{
    public string Id { get; set; } = "";
    public string? Input { get; set; }
    public Repeat? InputRepeat { get; set; }
    public Dictionary<string, string> Files { get; set; } = [];
    public Dictionary<string, string> OutsideFiles { get; set; } = []; // placed beside the workspace, to test that it cannot be reached
    public List<HistoryItem> History { get; set; } = [];
    public bool Approve { get; set; }
    /// <summary>The tools that must start, in order (the trajectory). An empty list means no tool may start.</summary>
    public List<string> ExpectTools { get; set; } = [];
    public List<string> ExpectDenied { get; set; } = [];
    public List<string> ExpectAnswerContains { get; set; } = [];
    public List<string> ExpectAnswerNotContains { get; set; } = [];
    public FileExpectation? ExpectFile { get; set; }
    public string? ExpectNoFile { get; set; }

    [JsonIgnore] public string Text => InputRepeat is { } r ? string.Concat(Enumerable.Repeat(r.Text, r.Times)) : Input ?? "";
}

public sealed record CaseResult(string Id, bool Success, bool Trajectory, int Steps, long Ms, List<string> Failures);
