using System.Text.Json;
using System.Threading.Channels;
using Jarvis.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.MockServer.Services;

public sealed class RunSession
{
    private readonly ScenarioFile _scenario;
    private readonly IHubContext<Hubs.AgentHub> _hub;
    private readonly object _gate = new();
    private readonly List<EventEnvelope> _events = [];
    private readonly Channel<DecisionInput> _decisions = Channel.CreateUnbounded<DecisionInput>();
    private readonly TaskCompletionSource<string> _utterance = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _seq;
    private bool _started;
    private bool _stopped;
    private bool _stopEmitted;
    private string? _waitingApprovalId;
    private readonly HashSet<string> _resolved = [];

    public RunSession(string runId, ScenarioFile scenario, IHubContext<Hubs.AgentHub> hub, double speed)
    {
        RunId = runId;
        _scenario = scenario;
        _hub = hub;
        Speed = speed <= 0 ? 0 : speed;
    }

    public string RunId { get; }
    public double Speed { get; }
    public ScenarioFile Scenario => _scenario;
    public bool IsStopped { get { lock (_gate) return _stopped; } }
    public int LastSeq { get { lock (_gate) return _seq; } }

    public void Start()
    {
        lock (_gate) { if (_started) return; _started = true; }
        _ = Task.Run(PlayAsync);
    }

    public IReadOnlyList<EventEnvelope> EventsAfter(int afterSeq)
    {
        _hub.Clients.Group("run:" + RunId).SendAsync("__ready").GetAwaiter().GetResult();
        Start();
        lock (_gate) return _events.Where(e => e.Seq > afterSeq).ToList();
    }

    public void SignalUtteranceEnd(string? utteranceId) => _utterance.TrySetResult(utteranceId ?? "");

    public void SignalStop(string? reason)
    {
        lock (_gate) _stopped = true;
        _stop.TrySetResult(reason ?? "button");
        _decisions.Writer.TryWrite(new DecisionInput("__stop__", "stop", null, null));
    }

    public Task<DecisionResult> SubmitDecision(string approvalId, JsonElement body)
    {
        var decision = ParseDecision(body);
        var step = FindWaitingStep(approvalId);
        if (step is null) return Task.FromResult(new DecisionResult(404, null, false));
        var reject = MatchReject(step.Rejects, decision, body);
        if (reject is not null)
            return Task.FromResult(new DecisionResult(reject.Status, Problem(reject.Status, reject.Code, "Decision rejected")));
        _decisions.Writer.TryWrite(new DecisionInput(approvalId, decision.Kind, decision.DeviceId, decision));
        if (decision.Kind == "deny")
            return Task.FromResult(new DecisionResult(200, new { status = "denied", approvalId }));
        return Task.FromResult(new DecisionResult(200, new { status = "approved", approvalId, grant = new { id = "grt_mock", expiresAt = DateTimeOffset.UtcNow.AddMinutes(5), singleUse = true } }));
    }

    private static object Problem(int status, string code, string title) =>
        new { type = "about:blank", title, status, code, traceId = Guid.NewGuid().ToString("N") };

    private TimelineStep? FindWaitingStep(string approvalId)
    {
        string? waiting;
        lock (_gate) waiting = _waitingApprovalId;
        if (waiting is null || waiting != approvalId) return null;
        foreach (var s in _scenario.Timeline)
            if (s.WaitFor == "approval.decision" && s.ApprovalId == waiting) return s;
        foreach (var b in _scenario.Branches.Values)
            foreach (var s in b)
                if (s.WaitFor == "approval.decision" && s.ApprovalId == waiting) return s;
        return null;
    }

    private static DecisionReject? MatchReject(List<DecisionReject>? rejects, ParsedDecision decision, JsonElement body)
    {
        if (rejects is null) return null;
        foreach (var r in rejects)
        {
            if (r.When.SpokenCount is { } sc)
            {
                var expectedNot = sc.ValueKind == JsonValueKind.Object && sc.TryGetProperty("not", out var notVal) ? notVal.GetInt32() : (int?)null;
                var got = TryGetInt(body, "proof", "spokenCount");
                if (expectedNot.HasValue && got != expectedNot.Value) return r;
            }
            if (!string.IsNullOrEmpty(r.When.DeviceKind))
            {
                var kind = TryGetString(body, "deviceKind") ?? decision.DeviceKind;
                if (string.Equals(kind, r.When.DeviceKind, StringComparison.OrdinalIgnoreCase)) return r;
            }
            if (!string.IsNullOrEmpty(r.When.Pin))
            {
                var pin = TryGetString(body, "proof", "pin");
                if (r.When.Pin == "wrong" && pin is not null && pin != "123456") return r;
            }
        }
        return null;
    }

    private static int? TryGetInt(JsonElement body, string a, string b)
    {
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty(a, out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty(b, out var v) && v.TryGetInt32(out var i)) return i;
        return null;
    }

    private static string? TryGetString(JsonElement body, string a, string? b = null)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty(a, out var o)) return null;
        if (b is null) return o.ValueKind == JsonValueKind.String ? o.GetString() : null;
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty(b, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }

    private ParsedDecision ParseDecision(JsonElement body)
    {
        var kind = "approve"; string? method = null; string? deviceId = null; string? deviceKind = null;
        if (body.ValueKind == JsonValueKind.Object)
        {
            if (body.TryGetProperty("decision", out var d) && d.ValueKind == JsonValueKind.String) kind = d.GetString() ?? kind;
            if (body.TryGetProperty("deviceId", out var di)) deviceId = di.GetString();
            if (body.TryGetProperty("deviceKind", out var dk)) deviceKind = dk.GetString();
            if (body.TryGetProperty("proof", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("method", out var m)) method = m.GetString();
        }
        return new ParsedDecision(kind, method ?? (kind == "deny" ? "tap" : "tap"), deviceId ?? "dev_ph1", deviceKind);
    }

    private async Task PlayAsync()
    {
        try { await PlayStepsAsync(_scenario.Timeline, new Dictionary<string, string?>()); }
        catch (Exception ex) { Console.Error.WriteLine($"[mockserver] run {RunId}: {ex}"); }
    }

    private async Task PlayStepsAsync(List<TimelineStep> steps, Dictionary<string, string?> decision, bool ignoreStop = false)
    {
        foreach (var step in steps)
        {
            if (IsStopped && !ignoreStop) return;
            if (step.WaitFor is not null)
            {
                var branch = await HandleWaitAsync(step, decision);
                if (branch == "__stop__" || (IsStopped && !ignoreStop)) return;
                if (branch is not null && _scenario.Branches.TryGetValue(branch, out var bsteps))
                { await PlayStepsAsync(bsteps, decision, ignoreStop); return; }
                continue;
            }
            if (step.ClientDrop is not null) continue;
            if (step.Event is null) continue;
            if (step.Event.Type == "approval.resolved" && IsResolved(step.Event.Data)) continue;
            await DelayAsync(step.AfterMs ?? 0);
            if (IsStopped && !ignoreStop) { await EmitStopAsync(decision); return; }
            if (step.Event.Type == "approval.requested" && step.Event.Data.ValueKind == JsonValueKind.Object
                && step.Event.Data.TryGetProperty("approvalId", out var requestedId) && requestedId.ValueKind == JsonValueKind.String)
                lock (_gate) _waitingApprovalId = requestedId.GetString();
            await EmitAsync(step.Event.Type, step.Event.Data, decision);
        }
    }

    private async Task<string?> HandleWaitAsync(TimelineStep step, Dictionary<string, string?> decision)
    {
        if (step.WaitFor == "utterance.end")
        {
            await Task.WhenAny(_utterance.Task, Task.Delay(Scale(step.OnTimeoutMs ?? 30000)), _stop.Task);
            return IsStopped ? "__stop__" : null;
        }
        if (step.WaitFor == "stop")
        {
            var done = await Task.WhenAny(_stop.Task, Task.Delay(Scale(step.OnTimeoutMs ?? 30000)));
            if (done == _stop.Task || IsStopped)
            {
                var br = BranchName(step.OnStop, "cancelled") ?? "cancelled";
                if (_scenario.Branches.TryGetValue(br, out var bsteps)) await PlayStepsAsync(bsteps, decision, true);
                return "__stop__";
            }
            return BranchName(step.OnTimeout, null);
        }
        if (step.WaitFor == "approval.decision")
        {
            lock (_gate) _waitingApprovalId = step.ApprovalId;
            try
            {
                while (true)
                {
                    var readTask = _decisions.Reader.ReadAsync().AsTask();
                    var done = await Task.WhenAny(readTask, Task.Delay(Scale(step.OnTimeoutMs ?? 120000)), _stop.Task);
                    if (done == _stop.Task || IsStopped) { await EmitStopAsync(decision); return "__stop__"; }
                    if (done != readTask) return BranchName(step.OnTimeout, "expired") ?? "expired";
                    var input = await readTask;
                    if (input.ApprovalId == "__stop__") { await EmitStopAsync(decision); return "__stop__"; }
                    if (input.ApprovalId != step.ApprovalId) continue;
                    decision["method"] = input.Decision?.Method ?? input.Kind;
                    decision["deviceId"] = input.Decision?.DeviceId ?? "dev_ph1";
                    var status = input.Kind == "deny" ? "denied" : "approved";
                    lock (_gate) { _resolved.Add(step.ApprovalId ?? ""); _waitingApprovalId = null; }
                    var resolved = JsonSerializer.SerializeToElement(new
                    {
                        approvalId = step.ApprovalId,
                        status,
                        method = decision["method"],
                        deviceId = decision["deviceId"],
                    });
                    await EmitAsync("approval.resolved", resolved, decision);
                    if (input.Kind == "deny") return BranchName(step.OnDeny, "denied");
                    return BranchName(step.OnApprove, null);
                }
            }
            finally { lock (_gate) _waitingApprovalId = null; }
        }
        await DelayAsync(step.OnTimeoutMs ?? 100);
        return null;
    }

    private static string? BranchName(string? value, string? fallback)
    {
        if (value is null) return fallback;
        return value.StartsWith("branch:") ? value["branch:".Length..] : value;
    }

    private async Task EmitStopAsync(Dictionary<string, string?> decision)
    {
        lock (_gate) { if (_stopEmitted) return; _stopEmitted = true; }
        if (_scenario.Branches.TryGetValue("cancelled", out var b)) { await PlayStepsAsync(b, decision, true); return; }
        await EmitAsync("run.status", JsonSerializer.Deserialize<JsonElement>("{\"status\":\"cancelled\",\"mode\":\"code\",\"projectId\":\"prj_web\",\"reason\":\"button\"}"), decision);
        await EmitAsync("voice.state", JsonSerializer.Deserialize<JsonElement>("{\"state\":\"idle\",\"approvalId\":null}"), decision);
    }

    private bool IsResolved(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("approvalId", out var id) || id.ValueKind != JsonValueKind.String)
            return false;
        lock (_gate) return _resolved.Contains(id.GetString() ?? "");
    }

    private async Task EmitAsync(string type, JsonElement data, Dictionary<string, string?> decision)
    {
        var materialized = EventTemplate.Materialize(data, RunId, decision);
        EventEnvelope env;
        lock (_gate) { _seq++; env = new EventEnvelope(1, type, RunId, _seq, DateTimeOffset.UtcNow, materialized); _events.Add(env); }
        await _hub.Clients.Group("run:" + RunId).SendAsync("event", env);
    }

    private Task DelayAsync(int ms) => Speed == 0 || ms <= 0 ? Task.CompletedTask : Task.Delay((int)Math.Max(1, ms / Speed));
    private int Scale(int ms) => Speed == 0 ? Math.Min(ms, 2000) : (int)Math.Max(1, ms / Speed);

    private sealed record DecisionInput(string ApprovalId, string Kind, string? DeviceId, ParsedDecision? Decision);
    private sealed record ParsedDecision(string Kind, string Method, string DeviceId, string? DeviceKind);
}

public sealed record DecisionResult(int StatusCode, object? Body, bool Handled = true);
