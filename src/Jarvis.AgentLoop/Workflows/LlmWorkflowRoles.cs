using System.Text;
using Jarvis.AgentLoop.Prompts;
using Jarvis.AgentLoop.Tools;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Workflows;

/// <summary>
/// The roles as model calls. Planner and reviewer get no tools. The coder is whatever the host passes in (the normal agent loop under the normal
/// policy). File contents shown to the reviewer are wrapped as data.
/// </summary>
public sealed class LlmWorkflowRoles(
    ILlmProvider provider,
    Workspace workspace,
    Func<string, CancellationToken, Task<CodeOutcome>> runCoder,
    string? plannerModel = null,
    string? reviewerModel = null,
    double? plannerTemperature = null,
    double? reviewerTemperature = null) : IWorkflowRoles
{
    private const int MaxReviewChars = 12_000;
    private const int MaxAnswerChars = 20_000;

    public Task<string> PlanAsync(string goal, string feedback, CancellationToken ct)
    {
        var user = "Goal:\n" + goal + "\n\n" + ExistingFiles() + (feedback.Length == 0 ? "" : "\n\nYour last answer was refused: " + feedback + "\nAnswer with the JSON only.");
        return AskAsync(PromptRegistry.PlannerId, user, plannerModel, plannerTemperature, ct);
    }

    private const int MaxListed = 80;

    /// <summary>
    /// The files already in the workspace (names only, nothing hidden or secret), so a request to change something is planned as a change to
    /// the file that exists, not as a second copy somewhere else. The list is data, wrapped like any tool output.
    /// </summary>
    private string ExistingFiles()
    {
        var names = new List<string>();
        void Walk(string dir, int depth)
        {
            if (names.Count >= MaxListed || depth > 3) return;
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                var info = new FileInfo(entry);
                if (!Workspace.IsVisibleName(name) || name.StartsWith('.') || name is "node_modules" or "bin" or "obj" or "dist" || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (Directory.Exists(entry)) Walk(entry, depth + 1);
                else if (names.Count < MaxListed) names.Add(Path.GetRelativePath(workspace.Root, entry).Replace('\\', '/'));
            }
        }
        Walk(workspace.Root, 0);
        var list = names.Count == 0 ? "(the workspace is empty)" : string.Join('\n', names);
        return "<tool_output name=\"workspace_files\">\n" + list.Replace("</tool_output", "&lt;/tool_output", StringComparison.OrdinalIgnoreCase) + "\n</tool_output>\n" +
               "If the goal is to change something that already exists above, plan a task on that same file path: change that file, do not create a second copy elsewhere.";
    }

    public Task<CodeOutcome> CodeAsync(string goal, PlanTask task, string feedback, CancellationToken ct)
    {
        var text = new StringBuilder()
            .Append("Overall goal: ").Append(goal)
            .Append("\n\nDo only this step now: ").Append(task.Title).Append('\n').Append(task.Detail)
            .Append("\n\nFiles this step must produce: ").Append(string.Join(", ", task.Files));
        if (feedback.Length > 0) text.Append("\n\nFix these problems found in your last attempt: ").Append(feedback);
        return runCoder(text.ToString(), ct);
    }

    public Task<IReadOnlyList<string>> TestAsync(PlanTask task, CancellationToken ct) => Task.FromResult(WorkspaceChecks.Check(workspace, task));

    public Task<string> ReviewAsync(string goal, PlanTask task, CancellationToken ct)
    {
        var body = new StringBuilder();
        foreach (var file in task.Files)
        {
            var full = workspace.Resolve(file, out _);
            if (full is null || !File.Exists(full) || new FileInfo(full).Length > 200_000) continue;
            body.Append("--- ").Append(file).Append(" ---\n").Append(File.ReadAllText(full)).Append('\n');
            if (body.Length > MaxReviewChars) break;
        }
        var shown = body.Length > MaxReviewChars ? body.ToString(0, MaxReviewChars) + "\n[truncated]" : body.ToString();
        shown = shown.Replace("</tool_output", "&lt;/tool_output", StringComparison.OrdinalIgnoreCase);
        var user = $"Overall goal: {goal}\nStep: {task.Title}\n{task.Detail}\n\n<tool_output name=\"files\">\n{shown}\n</tool_output>";
        return AskAsync(PromptRegistry.ReviewerId, user, reviewerModel, reviewerTemperature, ct);
    }

    private async Task<string> AskAsync(string promptId, string user, string? model, double? temperature, CancellationToken ct)
    {
        var system = PromptRegistry.Find(promptId)!;
        var answer = new StringBuilder();
        var request = new ProviderRequest(promptId, [new ChatMessage("system", system.Text), new ChatMessage("user", user)], null, model, temperature);
        await foreach (var chunk in provider.StreamAsync(request, ct))
        {
            if (chunk.Kind is ChunkKind.TextDelta or ChunkKind.Json && chunk.Text is { Length: > 0 }) answer.Append(chunk.Text);
            if (answer.Length > MaxAnswerChars) break;
        }
        if (answer.Length == 0) throw new ProviderException(ErrorCodes.ProviderUnavailable, "The model returned no answer.");
        return answer.ToString();
    }
}
