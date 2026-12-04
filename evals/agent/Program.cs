using System.Text.Json;
using Jarvis.AgentLoop;
using Jarvis.Evals.Agent;

// Agent eval: golden tasks through the real loop and tools, scored on success, trajectory (right tools in the right order), steps and latency.
//   dotnet run --project evals/agent [--min-pass 1.0] [--json path]
// The provider is the offline brain (deterministic, no key, no network, no cost). A live provider can be swapped in later behind the same loop.
var minPass = 1.0;
string? jsonPath = null;
var promptId = Jarvis.AgentLoop.Prompts.PromptRegistry.DefaultSystemId;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--min-pass" && i + 1 < args.Length) minPass = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
    else if (args[i] == "--json" && i + 1 < args.Length) jsonPath = args[++i];
    else if (args[i] == "--prompt" && i + 1 < args.Length) promptId = args[++i];
}
// --judge-live grades the calibration answers with a real model (needs GROQ_API_KEY or GEMINI_API_KEY; free tier, but it is a live call).
if (args.Contains("--judge-live")) return await JudgeCalibration.RunLiveAsync();
if (Jarvis.AgentLoop.Prompts.PromptRegistry.Find(promptId) is null)
{
    Console.Error.WriteLine($"unknown prompt id {promptId}; known: {string.Join(", ", Jarvis.AgentLoop.Prompts.PromptRegistry.Ids)}");
    return 2;
}

var cases = JsonSerializer.Deserialize<List<GoldenCase>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden.json")),
    new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
var results = new List<CaseResult>();
foreach (var c in cases) results.Add(await Harness.RunCase(c, new OfflineProvider(), promptId));
Console.WriteLine($"prompt {promptId}");

Console.WriteLine($"{"case",-34} {"ok",-5} {"traj",-5} {"steps",5} {"ms",6}");
foreach (var r in results)
{
    Console.WriteLine($"{r.Id,-34} {(r.Success ? "PASS" : "FAIL"),-5} {(r.Trajectory ? "yes" : "no"),-5} {r.Steps,5} {r.Ms,6}");
    foreach (var f in r.Failures) Console.WriteLine($"    - {f}");
}

var ms = results.Select(r => r.Ms).Order().ToList();
double Pct(double p) => ms.Count == 0 ? 0 : ms[Math.Min(ms.Count - 1, (int)Math.Ceiling(p * ms.Count) - 1)];
var passRate = results.Count == 0 ? 0 : results.Count(r => r.Success) / (double)results.Count;
var trajRate = results.Count == 0 ? 0 : results.Count(r => r.Trajectory) / (double)results.Count;
Console.WriteLine();
Console.WriteLine($"cases {results.Count} | success {passRate:P0} | trajectory {trajRate:P0} | steps/task {(results.Count == 0 ? 0 : results.Average(r => r.Steps)):0.0} | latency p50 {Pct(0.5)} ms, p95 {Pct(0.95)} ms");

if (jsonPath is not null)
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { prompt = promptId, cases = results.Count, successRate = passRate, trajectoryRate = trajRate, p50Ms = Pct(0.5), p95Ms = Pct(0.95), results }, new JsonSerializerOptions { WriteIndented = true }));

return passRate >= minPass ? 0 : 1;
