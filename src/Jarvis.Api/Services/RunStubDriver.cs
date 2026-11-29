using Jarvis.Api.Hubs;
using Jarvis.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace Jarvis.Api.Services;

/// <summary>Stub for W1: walks a run through run.status events. The agent loop (L2) replaces it.</summary>
public sealed class RunStubDriver(RunStore store, IHubContext<AgentHub> hub) : IRunDriver
{
    private static readonly string[] Steps =
        [RunStatus.Queued, RunStatus.Routing, RunStatus.Planning, RunStatus.Running, RunStatus.Succeeded];

    public TimeSpan StepDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    public void Start(string runId) => _ = Task.Run(() => DriveAsync(runId));
    public void Start(string runId, string? text) => Start(runId);
    public bool Stop(string runId) => false;

    private async Task DriveAsync(string runId)
    {
        foreach (var status in Steps)
        {
            if (status != RunStatus.Queued) await Task.Delay(StepDelay);
            var env = store.AppendStatus(runId, status);
            if (env is not null) await hub.Clients.Group(AgentHub.Group(runId)).SendAsync("event", env);
        }
    }
}
