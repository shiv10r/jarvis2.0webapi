namespace Jarvis.Contracts;

/// <summary>String constants for contract enums (strings so unknown values pass through).</summary>
public static class RunStatus
{
    public const string Queued = "queued", Routing = "routing", Planning = "planning", Running = "running",
        WaitingApproval = "waiting_approval", Succeeded = "succeeded", Failed = "failed", Cancelled = "cancelled";

    public static readonly string[] All = [Queued, Routing, Planning, Running, WaitingApproval, Succeeded, Failed, Cancelled];

    public static bool IsTerminal(string s) => s is Succeeded or Failed or Cancelled;
}

public static class EventTypes
{
    public const string RunStatus = "run.status", TranscriptPartial = "transcript.partial", TranscriptFinal = "transcript.final",
        RouteResult = "route.result", PlanProposed = "plan.proposed", PlanStepUpdated = "plan.step.updated",
        ToolCall = "tool.call", ApprovalRequested = "approval.requested", ApprovalResolved = "approval.resolved",
        RunnerOutput = "runner.output", RunnerStatus = "runner.status", ReplyDelta = "reply.delta",
        ReplyFinal = "reply.final", VoiceState = "voice.state", TtsAudio = "tts.audio", Usage = "usage", Error = "error";
}
