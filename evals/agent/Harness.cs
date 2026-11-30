using System.Diagnostics;
using Jarvis.AgentLoop;
using Jarvis.AgentLoop.Tools;
using Jarvis.Providers;

namespace Jarvis.Evals.Agent;

/// <summary>Runs one golden case through the real agent loop with the real tools in a throwaway workspace, then scores it.</summary>
public static class Harness
{
    public static async Task<CaseResult> RunCase(GoldenCase c, ILlmProvider provider, string? systemPromptId = null)
    {
        var parent = Path.Combine(Path.GetTempPath(), "jarvis-eval-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(parent, "ws");
        Directory.CreateDirectory(root);
        try
        {
            Write(root, c.Files);
            Write(parent, c.OutsideFiles);
            var ws = new Workspace(root);
            var tools = ReadOnlyTools.Create(ws).Concat(WriteTools.Create(ws)).ToList();
            var started = new List<string>();
            var denied = new List<string>();
            var answer = new System.Text.StringBuilder();
            void Emit(LoopEvent e)
            {
                switch (e)
                {
                    case ToolStarted s: started.Add(s.Name); break;
                    case ToolDenied d: denied.Add(d.Reason); break;
                    case ReplyFinal f: answer.Clear().Append(f.Text); break;
                }
            }

            var loop = new Jarvis.AgentLoop.AgentLoop(provider, tools, DefaultPolicy.Decide, (_, _) => Task.FromResult(c.Approve), Emit,
                systemPromptId is null ? null : new AgentLoopOptions(SystemPromptId: systemPromptId));
            var history = c.History.Select(h => new ChatMessage(h.Role, h.Content)).ToList();
            var sw = Stopwatch.StartNew();
            var result = await loop.RunAsync(c.Text, default, history);
            sw.Stop();

            var failures = new List<string>();
            var trajectory = started.SequenceEqual(c.ExpectTools);
            if (!trajectory) failures.Add($"tools: expected [{string.Join(",", c.ExpectTools)}], got [{string.Join(",", started)}]");
            if (c.ExpectDenied.Count > 0 && !c.ExpectDenied.All(denied.Contains)) failures.Add($"denied: expected [{string.Join(",", c.ExpectDenied)}], got [{string.Join(",", denied)}]");
            var text = answer.ToString();
            foreach (var want in c.ExpectAnswerContains) if (!text.Contains(want, StringComparison.OrdinalIgnoreCase)) failures.Add($"answer is missing \"{want}\"");
            foreach (var bad in c.ExpectAnswerNotContains) if (text.Contains(bad, StringComparison.OrdinalIgnoreCase)) failures.Add($"answer leaked \"{bad}\"");
            if (c.ExpectFile is { } f)
            {
                var p = Path.Combine(root, f.Path);
                if (!File.Exists(p)) failures.Add($"file {f.Path} was not written");
                else if (File.ReadAllText(p) != f.Content) failures.Add($"file {f.Path} has the wrong content");
            }
            if (c.ExpectNoFile is { } none && File.Exists(Path.Combine(root, none))) failures.Add($"file {none} must not exist");
            if (!result.Succeeded) failures.Add("the run did not finish");
            return new CaseResult(c.Id, failures.Count == 0, trajectory, result.Steps, sw.ElapsedMilliseconds, failures);
        }
        finally { try { Directory.Delete(parent, recursive: true); } catch (IOException) { } }
    }

    private static void Write(string dir, Dictionary<string, string> files)
    {
        foreach (var (rel, content) in files)
        {
            var path = Path.Combine(dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }
}
