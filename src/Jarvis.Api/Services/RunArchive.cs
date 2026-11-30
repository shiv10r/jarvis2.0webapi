using System.Text.Json;
using System.Text.RegularExpressions;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

/// <summary>A finished run as it is kept on disk: the detail, every event, and who started it.</summary>
public sealed record ArchivedRun(RunDetail Detail, List<EventEnvelope> Events, string? OwnerId, bool Demo);

/// <summary>Where finished runs survive a restart. A Postgres version (Npgsql) can replace the file one behind this interface.</summary>
public interface IRunArchive
{
    void Save(ArchivedRun run);
    IReadOnlyList<ArchivedRun> LoadAll();
    void Delete(string runId);
}

/// <summary>
/// One JSON file per finished run in a folder. File names come from the run id and only ids shaped like our own ({run_ + 10 hex}) are ever
/// turned into a path. Writes are atomic (temp file, then move). A damaged or oversized file is skipped on load; it never stops the server.
/// </summary>
public sealed partial class FileRunArchive : IRunArchive
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private readonly string _dir;

    [GeneratedRegex("^run_[0-9a-f]{10}$")] private static partial Regex SafeId();

    public FileRunArchive(string directory)
    {
        _dir = Path.GetFullPath(directory);
        Directory.CreateDirectory(_dir);
    }

    private string PathFor(string runId) =>
        SafeId().IsMatch(runId) ? Path.Combine(_dir, runId + ".json") : throw new ArgumentException("unsafe run id");

    public void Save(ArchivedRun run)
    {
        var path = PathFor(run.Detail.Id);
        var temp = path + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(run, Json.Options));
        File.Move(temp, path, overwrite: true);
    }

    public IReadOnlyList<ArchivedRun> LoadAll()
    {
        var all = new List<ArchivedRun>();
        foreach (var file in Directory.EnumerateFiles(_dir, "run_*.json"))
        {
            try
            {
                if (!SafeId().IsMatch(Path.GetFileNameWithoutExtension(file)) || new FileInfo(file).Length > MaxFileBytes) continue;
                var run = JsonSerializer.Deserialize<ArchivedRun>(File.ReadAllText(file), Json.Options);
                if (run?.Detail is not null && run.Detail.Id == Path.GetFileNameWithoutExtension(file) && RunStatus.IsTerminal(run.Detail.Status))
                    all.Add(run);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { /* skip a damaged file */ }
        }
        return all;
    }

    public void Delete(string runId)
    {
        try { File.Delete(PathFor(runId)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { /* already gone */ }
    }
}
