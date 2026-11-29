using System.Collections.Concurrent;
using Jarvis.Contracts;

namespace Jarvis.Api.Services;

public sealed class ProjectStore
{
    private readonly ConcurrentDictionary<string, Project> _projects = new(StringComparer.Ordinal);

    public bool Add(Project project) => _projects.TryAdd(project.Id, project);

    public Project? Get(string id) => _projects.TryGetValue(id, out var project) ? project : null;

    public bool Replace(Project project)
    {
        if (!_projects.ContainsKey(project.Id)) return false;
        _projects[project.Id] = project;
        return true;
    }

    public IReadOnlyList<Project> List() =>
        _projects.Values.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();

    public bool NameExists(string name) =>
        _projects.Values.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
