using static Jarvis.Providers.Tests.Helpers;

namespace Jarvis.Providers.Tests;

public static class UsageTests
{
    public static async Task Run()
    {
        // one wait and a second round before the last (fallback) provider
        var waits = new List<TimeSpan>();
        var busyOnce = new ScriptedProvider("busy", n => n == 1 ? throw new ProviderException(ErrorCodes.ProviderUnavailable, "busy") : Task.CompletedTask);
        var fallback = new ScriptedProvider("offline", _ => Task.CompletedTask);
        var options = new ProviderRouterOptions { BusyRetryDelay = TimeSpan.FromSeconds(3), Delay = (d, _) => { waits.Add(d); return Task.CompletedTask; } };
        var chunks = await Collect(new ProviderRouter([busyOnce, fallback], options), P1());
        Check.That(chunks[^1].Usage!.Provider == "busy" && fallback.Calls == 0 && waits.Count == 1, "a busy live model is tried again before the fallback");

        var always = new ScriptedProvider("busy2", _ => throw new ProviderException(ErrorCodes.ProviderUnavailable, "busy"));
        var fallback2 = new ScriptedProvider("offline2", _ => Task.CompletedTask);
        waits.Clear();
        chunks = await Collect(new ProviderRouter([always, fallback2], options), P1());
        Check.That(chunks[^1].Usage!.Provider == "offline2" && always.Calls == 2 && waits.Count == 1, "only one retry round, then the fallback");

        var ledger = new UsageLedger(maxEntries: 3);
        var seen = new List<UsageEntry>();
        var metered = new MeteredProvider(new ScriptedProvider("m", _ => Task.CompletedTask), ledger, "run_1", seen.Add);
        await Collect(metered, Req("x", "workflow.planner@1"));
        Check.That(seen.Count == 1 && seen[0].RunId == "run_1" && seen[0].Role == "workflow.planner" && seen[0].InputTokens == 1 && seen[0].LatencyMs >= 0, "a call is recorded with run and role");

        for (var i = 0; i < 5; i++) ledger.Add(new UsageEntry(DateTimeOffset.UnixEpoch.AddSeconds(i), "run_2", "agent", "p", "model", 10, 5, 100 * (i + 1), 10, 0.5m, false));
        Check.That(ledger.Recent().Count == 3, "the ledger keeps only the newest entries");

        var report = UsageReport.Build(ledger.Recent());
        Check.That(report.Total.Calls == 3 && report.Total.InputTokens == 30 && report.Total.OutputTokens == 15 && report.Total.CostUsd == 1.5m, "totals");
        Check.That(report.Total.LatencyP50Ms == 400 && report.Total.LatencyP95Ms == 500, "latency percentiles");
        Check.That(report.ByRole.Single().Name == "agent" && report.ByModel.Single().Name == "p/model" && report.ByRun.Single().Name == "run_2", "grouped by role, model and run");
        Check.That(UsageReport.Build([]).Total.Calls == 0, "an empty ledger gives zeros");

        var prices = new PriceTable(name => name == "Jarvis:Prices:model:In" ? "2" : name == "Jarvis:Prices:model:Out" ? "4" : null);
        Check.That(prices.Cost("model", 1_000_000, 500_000) == 4m && prices.Cost("unknown", 999, 999) == 0m, "cost comes only from configured prices");

        Check.That(ModelChoice.For("groq:llama", "groq-2") == "llama" && ModelChoice.For("groq:llama", "gemini") is null
            && ModelChoice.For(null, "groq") is null && ModelChoice.For("plain", "gemini") == "plain" && ModelChoice.For("qwen:7b", "groq") == "qwen:7b", "a prefixed model only applies to its provider");
    }
}
