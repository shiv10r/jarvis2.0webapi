using System.Text.Json;
using Jarvis.AgentLoop.Evaluation;
using Jarvis.Providers;

namespace Jarvis.Evals.Agent;

public sealed record CalibrationCase(string Id, string Question, string Rubric, string Answer, bool Expect);

/// <summary>Measures the judge itself before trusting it: answers with a known verdict, and how often the judge agrees.</summary>
public static class JudgeCalibration
{
    public static async Task<(int Agreed, int Scored, int Total)> RunAsync(ILlmProvider provider, IReadOnlyList<CalibrationCase> cases, Action<string> print)
    {
        var judge = new Judge(provider);
        int agreed = 0, scored = 0;
        foreach (var c in cases)
        {
            var r = await judge.ScoreAsync(c.Question, c.Rubric, c.Answer, default);
            if (r is null) { print($"{c.Id}: no valid score"); continue; }
            scored++;
            if (r.Passed == c.Expect) agreed++;
            print($"{c.Id}: score {r.Score}, expected {(c.Expect ? "pass" : "fail")}, got {(r.Passed ? "pass" : "fail")}");
        }
        return (agreed, scored, cases.Count);
    }

    public static IReadOnlyList<CalibrationCase> Load() => JsonSerializer.Deserialize<List<CalibrationCase>>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "judge-calibration.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];

    public static async Task<int> RunLiveAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        if (Jarvis.Providers.Live.ProviderRegistry.Configured(env).Count == 0)
        {
            Console.Error.WriteLine("set GROQ_API_KEY or GEMINI_API_KEY to judge with a real model");
            return 2;
        }
        var provider = Jarvis.Providers.Live.ProviderRegistry.Build(env, http, new Jarvis.AgentLoop.OfflineProvider(modelsConfigured: true));
        var (agreed, scored, total) = await RunAsync(provider, Load(), Console.WriteLine);
        Console.WriteLine($"judge agreement {agreed}/{scored} scored, {total} cases");
        return scored == total && agreed >= total * 0.8 ? 0 : 1;
    }
}
