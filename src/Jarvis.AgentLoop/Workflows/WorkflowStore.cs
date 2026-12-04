using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Jarvis.AgentLoop.Workflows;

public interface IWorkflowStore
{
    void Save(WorkflowState state);
    WorkflowState? Load(string id);
}

public sealed class MemoryWorkflowStore : IWorkflowStore
{
    private readonly ConcurrentDictionary<string, string> _saved = new();
    public void Save(WorkflowState state) => _saved[state.Id] = WorkflowJson.Write(state);
    public WorkflowState? Load(string id) => _saved.TryGetValue(id, out var json) ? WorkflowJson.Read(json) : null;
}

/// <summary>One JSON file per run. The id must be a plain name, so it can never point outside the folder.</summary>
public sealed partial class FileWorkflowStore(string folder) : IWorkflowStore
{
    [GeneratedRegex("^[A-Za-z0-9_-]{1,80}$", RegexOptions.NonBacktracking)] private static partial Regex PlainName();

    public void Save(WorkflowState state)
    {
        var path = PathFor(state.Id) ?? throw new ArgumentException("invalid workflow id");
        Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        File.WriteAllText(temp, WorkflowJson.Write(state));
        File.Move(temp, path, overwrite: true); // a crash never leaves half a file
    }

    public WorkflowState? Load(string id)
    {
        var path = PathFor(id);
        if (path is null || !File.Exists(path)) return null;
        try { return WorkflowJson.Read(File.ReadAllText(path)); }
        catch (JsonException) { return null; }
    }

    private string? PathFor(string id) => PlainName().IsMatch(id) ? Path.Combine(folder, id + ".workflow.json") : null;
}

internal static class WorkflowJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public static string Write(WorkflowState s) => JsonSerializer.Serialize(s, Options);
    public static WorkflowState? Read(string json) => JsonSerializer.Deserialize<WorkflowState>(json, Options);
}
