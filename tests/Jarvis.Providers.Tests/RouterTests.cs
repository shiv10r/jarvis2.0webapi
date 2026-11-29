using static Jarvis.Providers.Tests.Helpers;

namespace Jarvis.Providers.Tests;

public static class RouterTests
{
    private static readonly ProviderRouterOptions Fast = new() { FirstTokenDeadline = TimeSpan.FromMilliseconds(150) };

    public static async Task Run()
    {
        // failover on error: first mock fails, second succeeds, usage.failover is true
        var failing = MockWithDefault("a", "{\"kind\":\"error\",\"code\":\"provider_unavailable\"}");
        var good = MockWithDefault("b", "{\"kind\":\"text\",\"text\":\"fine\",\"usage\":{\"inputTokens\":5,\"outputTokens\":1,\"latencyMs\":9,\"firstTokenMs\":3}}");
        var chunks = await Collect(new ProviderRouter([failing, good], Fast), P1());
        Check.That(string.Concat(chunks.Where(c => c.Kind == ChunkKind.TextDelta).Select(c => c.Text)) == "fine", "failover reaches second provider");
        Check.That(chunks[^1].Usage is { Failover: true, Provider: "b", CostUsd: 0m }, "usage.failover true after failover");

        // no failover flag when the first provider succeeds
        var direct = await Collect(new ProviderRouter([good, failing], Fast), P1());
        Check.That(direct[^1].Usage is { Failover: false }, "usage.failover false on first-provider success");

        // first-token deadline: provider ignores cancellation and hangs
        var hang = new ScriptedProvider("hang", _ => Task.Delay(TimeSpan.FromSeconds(5)));
        var ok = new ScriptedProvider("ok", _ => Task.CompletedTask);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = await Collect(new ProviderRouter([hang, ok], Fast), P1());
        Check.That(sw.ElapsedMilliseconds < 2000 && t[0].Text == "ok" && t[^1].Usage!.Failover, "first-token deadline fails over without waiting for hung provider");

        // mock error kind timeout also fails over
        var tmo = MockWithDefault("t", "{\"kind\":\"error\",\"code\":\"timeout\"}");
        Check.That((await Collect(new ProviderRouter([tmo, ok], Fast), P1()))[0].Text == "ok", "mock timeout error fails over");

        // mock_fixture_missing must not fail over to the next provider
        var emptyStore = new Mock.MockProvider(new Mock.MockFixtureStore(Path.Combine(Path.GetTempPath(), "jv-none-" + Guid.NewGuid().ToString("N"))), "empty");
        var ok2 = new ScriptedProvider("ok2", _ => Task.CompletedTask);
        var ex = await Fails(new ProviderRouter([emptyStore, ok2], Fast), P1());
        Check.That(ex?.Code == "mock_fixture_missing" && ok2.Calls == 0, "mock_fixture_missing surfaces, no fall-through");

        // all fail -> provider_unavailable
        var ex2 = await Fails(new ProviderRouter([failing, tmo], Fast), P1());
        Check.That(ex2?.Code == "provider_unavailable", "all providers failed -> provider_unavailable");

        await Breaker();
    }

    private static async Task Breaker()
    {
        var clock = new FakeClock();
        var opts = new ProviderRouterOptions
        {
            FirstTokenDeadline = TimeSpan.FromMilliseconds(150), FailureThreshold = 2,
            OpenDuration = TimeSpan.FromSeconds(30), Clock = clock,
        };
        var healthy = false;
        var flaky = new ScriptedProvider("flaky", _ => healthy ? Task.CompletedTask : throw new ProviderException("provider_unavailable", "down"));
        var backup = new ScriptedProvider("backup", _ => Task.CompletedTask);
        var router = new ProviderRouter([flaky, backup], opts);

        await Collect(router, P1());
        Check.That(!router.IsCircuitOpen("flaky"), "breaker closed after 1 failure");
        await Collect(router, P1());
        Check.That(router.IsCircuitOpen("flaky") && flaky.Calls == 2, "breaker opens at threshold");
        await Collect(router, P1());
        Check.That(flaky.Calls == 2 && backup.Calls == 3, "open breaker skips provider");

        clock.Advance(TimeSpan.FromSeconds(31));
        await Collect(router, P1()); // half-open probe fails -> reopens
        Check.That(flaky.Calls == 3 && router.IsCircuitOpen("flaky"), "half-open probe failure reopens");
        await Collect(router, P1());
        Check.That(flaky.Calls == 3, "still skipped right after reopen");

        healthy = true;
        clock.Advance(TimeSpan.FromSeconds(31));
        var r = await Collect(router, P1());
        Check.That(flaky.Calls == 4 && !router.IsCircuitOpen("flaky") && !r[^1].Usage!.Failover, "half-open probe success closes breaker");
    }
}
