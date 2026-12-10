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

    private readonly ConcurrentDictionary<string, string> _unsaved = new(); // what the disk would not take: still there for "Continue build" while this server runs

    public void Save(WorkflowState state)
    {
        var path = PathFor(state.Id) ?? throw new ArgumentException("invalid workflow id");
        var temp = path + ".tmp";
        var json = WorkflowJson.Write(state);
        // On Windows another program (antivirus, an indexer) can hold the file for a moment. Saved progress only matters for continuing later,
        // so try again a few times and then carry on: it must never end a build that is going well.
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(temp, json);
                File.Move(temp, path, overwrite: true); // a crash never leaves half a file
                _unsaved.TryRemove(state.Id, out _);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(25 * attempt); }
        }
        _unsaved[state.Id] = json;
    }

    public WorkflowState? Load(string id)
    {
        if (_unsaved.TryGetValue(id, out var kept)) return WorkflowJson.Read(kept);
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
