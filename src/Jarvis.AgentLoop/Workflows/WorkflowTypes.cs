using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Workflows;

public enum PhaseKind { Plan, Code, Test, Review }

public enum WorkflowStatus { Running, Succeeded, Failed, Cancelled }

public sealed record PlanTask(string Title, string Detail, IReadOnlyList<string> Files);

/// <summary>Reply is set only when there is nothing to build: the planner answered the person directly.</summary>
public sealed record WorkflowPlan(string Summary, IReadOnlyList<PlanTask> Tasks, string? Reply = null);

public sealed record CodeOutcome(bool Succeeded, string Summary);

public sealed class WorkflowStep
{
    public required string Id { get; set; }
    public PhaseKind Kind { get; set; }
    public int Task { get; set; } = -1;
    public StepState State { get; set; } = StepState.Pending;
    public int Attempt { get; set; } = 1;
    public string Note { get; set; } = "";
    public long LatencyMs { get; set; }
    public WorkflowStep Copy() => (WorkflowStep)MemberwiseClone();
}

/// <summary>Everything needed to continue a run after a restart. Saved after every transition.</summary>
public sealed class WorkflowState
{
    public required string Id { get; set; }
    public required string Goal { get; set; }
    /// <summary>Who started the run, so an interrupted one can be continued after a restart.</summary>
    public string? Owner { get; set; }
    public WorkflowStatus Status { get; set; } = WorkflowStatus.Running;
    public WorkflowPlan? Plan { get; set; }
    public bool PlanApproved { get; set; }
    public PhaseKind Next { get; set; } = PhaseKind.Plan;
    public int TaskIndex { get; set; }
    public int CodeAttempts { get; set; }
    public int ReviewRounds { get; set; }
    public string Feedback { get; set; } = "";
    public string? Error { get; set; }
    public string? ContinuedBy { get; set; }
    public List<WorkflowStep> Steps { get; set; } = [];

    public static WorkflowState New(string id, string goal) => new() { Id = id, Goal = goal };

    /// <summary>The same plan and progress under a new run id, ready to run again with fresh attempts.</summary>
    public WorkflowState ContinueAs(string id) => new()
    {
        Id = id, Goal = Goal, Owner = Owner, Plan = Plan, PlanApproved = PlanApproved, Next = Next == PhaseKind.Plan ? PhaseKind.Plan : PhaseKind.Code,
        TaskIndex = TaskIndex, Feedback = Feedback,
    };
}

public sealed record WorkflowLimits(int MaxTasks = 8, int MaxCodeAttempts = 3, int MaxReviewRounds = 2, int MaxSteps = 60, int ModelTries = 3);

/// <summary>The model-facing work of each role. The engine owns order, limits, retries and state; it never calls a model itself.</summary>
public interface IWorkflowRoles
{
    Task<string> PlanAsync(string goal, string feedback, CancellationToken ct);
    Task<CodeOutcome> CodeAsync(string goal, PlanTask task, string feedback, CancellationToken ct);
    Task<IReadOnlyList<string>> TestAsync(PlanTask task, CancellationToken ct);
    Task<string> ReviewAsync(string goal, PlanTask task, CancellationToken ct);
}
