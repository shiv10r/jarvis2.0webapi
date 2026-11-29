using System.Runtime.CompilerServices;
using Jarvis.Providers;
using Jarvis.Providers.Mock;

namespace Jarvis.Providers.Tests;

public static class Check
{
    public static int Passed, Failed;

    public static void That(bool condition, string name)
    {
        if (condition) { Passed++; Console.WriteLine($"PASS {name}"); }
        else { Failed++; Console.WriteLine($"FAIL {name}"); }
    }
}

public sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Provider with scripted behaviour: ok, throw, or hang (ignores cancellation to prove the deadline is enforced).</summary>
public sealed class ScriptedProvider(string name, Func<int, Task> onCall) : ILlmProvider
{
    public int Calls;
    public string Name => name;

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(
        ProviderRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var n = Interlocked.Increment(ref Calls);
        await onCall(n);
        yield return new ProviderChunk(ChunkKind.TextDelta, Text: "ok");
        yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord(name, "m", request.PromptId, 1, 1, 0m, 1, 1, false));
    }
}

public static class Helpers
{
    public static ProviderRequest Req(string input, string promptId = "router@3") =>
        new(promptId, [new ChatMessage("user", input)]);

    public static async Task<List<ProviderChunk>> Collect(ILlmProvider p, ProviderRequest r)
    {
        var list = new List<ProviderChunk>();
        await foreach (var c in p.StreamAsync(r, CancellationToken.None)) list.Add(c);
        return list;
    }

    public static async Task<ProviderException?> Fails(ILlmProvider p, ProviderRequest r)
    {
        try { await Collect(p, r); return null; }
        catch (ProviderException ex) { return ex; }
    }

    public static string FixtureRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "fixtures", "model"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("fixtures/model not found"), "fixtures", "model");
    }

    /// <summary>Temp fixture root with one default.json per promptId "p@1" holding the given response JSON.</summary>
    public static MockProvider MockWithDefault(string name, string responseJson)
    {
        var root = Path.Combine(Path.GetTempPath(), "jv-mock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "p@1"));
        File.WriteAllText(Path.Combine(root, "p@1", "default.json"), "{\"promptId\":\"p@1\",\"response\":" + responseJson + "}");
        return new MockProvider(new MockFixtureStore(root), name);
    }

    public static ProviderRequest P1(string input = "x") => Req(input, "p@1");
}
