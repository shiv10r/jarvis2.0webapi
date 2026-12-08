using System.Text.Json;
using System.Text.RegularExpressions;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Workflows;

/// <summary>The tester role: checks that need no model and run no code. Each problem is a short sentence the coder can act on.</summary>
public static partial class WorkspaceChecks
{
    private const int MaxFileBytes = 200_000;

    [GeneratedRegex("<(?:script[^>]*?\\ssrc|link[^>]*?\\shref)\\s*=\\s*[\"']([^\"'?#]+)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Reference();

    public static IReadOnlyList<string> Check(Workspace ws, PlanTask task)
    {
        var problems = new List<string>();
        foreach (var file in task.Files)
        {
            var full = ws.Resolve(file, out var why);
            if (full is null) { problems.Add($"{Shown(file)}: the path is not allowed ({why})"); continue; }
            if (!File.Exists(full)) { problems.Add($"{Shown(file)}: the file was not created"); continue; }
            var info = new FileInfo(full);
            if (info.Length == 0) { problems.Add($"{Shown(file)}: the file is empty"); continue; }
            if (info.Length > MaxFileBytes) { problems.Add($"{Shown(file)}: the file is too large"); continue; }
            var text = File.ReadAllText(full);
            var ext = Path.GetExtension(full).ToLowerInvariant();
            problems.AddRange(CutOff(file, ext, text));
            if (ext == ".json" && !IsJson(text)) problems.Add($"{Shown(file)}: this is not valid JSON");
            if (ext is ".html" or ".htm") problems.AddRange(MissingReferences(ws, file, text));
            if (ext is ".js" or ".mjs") problems.AddRange(BrokenImports(ws, file, text));
            if (WriteTools.Advice(file, text).Length > 0) problems.Add($"{Shown(file)}: style is written as a text string, which makes React show a blank page");
        }
        return problems;
    }

    private static IEnumerable<string> MissingReferences(Workspace ws, string file, string html)
    {
        var slash = file.Replace('\\', '/').LastIndexOf('/');
        var folder = slash < 0 ? "" : file.Replace('\\', '/')[..(slash + 1)];
        foreach (var target in Reference().Matches(html).Select(m => m.Groups[1].Value.Trim()).Distinct().Take(20))
        {
            if (target.Contains("://", StringComparison.Ordinal) || target.StartsWith("//", StringComparison.Ordinal) || target.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
            var relative = folder + target.TrimStart('.', '/');
            var full = ws.Resolve(relative, out _);
            if (full is null || !File.Exists(full)) yield return $"{Shown(file)}: it loads {Shown(target)}, which does not exist";
        }
    }

    private static bool IsJson(string text)
    {
        try { using var _ = JsonDocument.Parse(text); return true; }
        catch (JsonException) { return false; }
    }

    private static string Shown(string s) => s.Length <= 120 ? s : s[..120];
}
