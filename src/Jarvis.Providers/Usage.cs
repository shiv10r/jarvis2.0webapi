using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Jarvis.Providers;

/// <summary>One model call: who asked (run and role), which model answered, how much it used and how long it took.</summary>
public sealed record UsageEntry(DateTimeOffset At, string? RunId, string Role, string Provider, string Model,
    int InputTokens, int OutputTokens, int LatencyMs, int FirstTokenMs, decimal CostUsd, bool Failover, string PromptId = "");

public sealed record UsageGroup(string Name, int Calls, long InputTokens, long OutputTokens, decimal CostUsd, int LatencyP50Ms, int LatencyP95Ms);

public sealed record UsageReport(UsageGroup Total, IReadOnlyList<UsageGroup> ByRole, IReadOnlyList<UsageGroup> ByModel, IReadOnlyList<UsageGroup> ByRun)
{
    public static UsageReport Build(IReadOnlyList<UsageEntry> entries)
    {
        IReadOnlyList<UsageGroup> By(Func<UsageEntry, string?> key) => entries.Where(e => key(e) is not null).GroupBy(e => key(e)!)
            .Select(g => Group(g.Key, g.ToList())).OrderByDescending(g => g.InputTokens + g.OutputTokens).Take(50).ToList();
        return new UsageReport(Group("total", entries), By(e => e.Role), By(e => e.Provider + "/" + e.Model), By(e => e.RunId));
    }

    private static UsageGroup Group(string name, IReadOnlyList<UsageEntry> e)
    {
        var latencies = e.Select(x => x.LatencyMs).Order().ToList();
        int At(double q) => latencies.Count == 0 ? 0 : latencies[Math.Clamp((int)Math.Ceiling(q * latencies.Count) - 1, 0, latencies.Count - 1)];
        return new UsageGroup(name, e.Count, e.Sum(x => (long)x.InputTokens), e.Sum(x => (long)x.OutputTokens), e.Sum(x => x.CostUsd), At(0.5), At(0.95));
    }
}

/// <summary>The newest model calls, in memory. Thread-safe.</summary>
public sealed class UsageLedger(int maxEntries = 5000)
{
    private readonly object _gate = new();
    private readonly Queue<UsageEntry> _entries = new();

    public void Add(UsageEntry entry)
    {
        lock (_gate)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > maxEntries) _entries.Dequeue();
        }
    }

    public IReadOnlyList<UsageEntry> Recent()
    {
        lock (_gate) return _entries.ToList();
    }
}

/// <summary>Prices per million tokens come only from configuration (Jarvis:Prices:&lt;model&gt;:In and :Out). Without them the cost is 0: free tiers cost nothing and a guessed price would mislead.</summary>
public sealed class PriceTable(Func<string, string?> setting)
{
    public decimal Cost(string model, int inputTokens, int outputTokens)
    {
        decimal Price(string side) => decimal.TryParse(setting($"Jarvis:Prices:{model}:{side}"), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && p > 0 ? p : 0m;
        return (Price("In") * inputTokens + Price("Out") * outputTokens) / 1_000_000m;
    }
}

/// <summary>Records every call that reports usage. It changes nothing about the answer.</summary>
public sealed class MeteredProvider(ILlmProvider inner, UsageLedger ledger, string? runId = null, Action<UsageEntry>? recorded = null, PriceTable? prices = null) : ILlmProvider
{
    public string Name => inner.Name;

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        await foreach (var chunk in inner.StreamAsync(request, cancellationToken))
        {
            if (chunk.Usage is { } u)
            {
                var role = request.PromptId.Split('@')[0];
                var entry = new UsageEntry(DateTimeOffset.UtcNow, runId, role, u.Provider, u.Model, u.InputTokens, u.OutputTokens,
                    u.LatencyMs > 0 ? u.LatencyMs : (int)watch.ElapsedMilliseconds, u.FirstTokenMs,
                    u.CostUsd > 0 ? u.CostUsd : prices?.Cost(u.Model, u.InputTokens, u.OutputTokens) ?? 0m, u.Failover, request.PromptId);
                ledger.Add(entry);
                recorded?.Invoke(entry);
            }
            yield return chunk;
        }
    }
}

/// <summary>"groq:name" applies only to Groq, so a model chosen for one provider is never sent to another after a failover.</summary>
public static class ModelChoice
{
    private static readonly string[] Providers = ["groq", "gemini"];

    public static string? For(string? requested, string provider)
    {
        if (string.IsNullOrWhiteSpace(requested)) return null;
        var colon = requested.IndexOf(':');
        if (colon < 0 || !Providers.Contains(requested[..colon], StringComparer.OrdinalIgnoreCase)) return requested;
        return provider.StartsWith(requested[..colon], StringComparison.OrdinalIgnoreCase) ? requested[(colon + 1)..] : null;
    }
}
