using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

internal static class UsageTrackerTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS helpers: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL helpers: {name}: {e.Message}"); }
        }
        void Eq(int want, int got, string what) { if (want != got) throw new Exception($"{what}: want {want}, got {got}"); }
        void True(bool v, string what) { if (!v) throw new Exception(what); }

        var start = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        await T("record and read", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock);
            tracker.Record("groq", 10, 5);
            Eq(15, tracker.TokensToday("groq"), "tokens");
            Eq(0, tracker.TokensToday("other"), "unknown provider");
            return Task.CompletedTask;
        });

        await T("two providers are counted separately", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock);
            tracker.Record("groq", 10, 0);
            tracker.Record("gemini", 3, 4);
            Eq(10, tracker.TokensToday("groq"), "groq");
            Eq(7, tracker.TokensToday("gemini"), "gemini");
            return Task.CompletedTask;
        });

        await T("the limit is hit at the limit and not before", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock, new Dictionary<string, int> { ["groq"] = 100, ["gemini"] = 50 });
            tracker.Record("groq", 99, 0);
            True(!tracker.IsOverLimit("groq"), "below limit");
            tracker.Record("groq", 0, 1);
            True(tracker.IsOverLimit("groq"), "at limit");
            True(!tracker.IsOverLimit("gemini"), "another provider");
            return Task.CompletedTask;
        });

        await T("a provider without a limit is never over", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock, new Dictionary<string, int> { ["groq"] = 10 });
            tracker.Record("gemini", 1000, 1000);
            True(!tracker.IsOverLimit("gemini"), "no limit");
            return Task.CompletedTask;
        });

        await T("yesterday's totals do not count after UTC midnight", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock, new Dictionary<string, int> { ["groq"] = 20 });
            tracker.Record("groq", 20, 0);
            True(tracker.IsOverLimit("groq"), "yesterday's limit");
            clock.Advance(TimeSpan.FromDays(1));
            Eq(0, tracker.TokensToday("groq"), "today's total");
            True(!tracker.IsOverLimit("groq"), "today's limit");
            return Task.CompletedTask;
        });

        await T("negative numbers count as zero", () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock);
            tracker.Record("groq", -50, 7);
            Eq(7, tracker.TokensToday("groq"), "clamped total");
            return Task.CompletedTask;
        });

        await T("100 parallel records of 1 token give exactly 100", async () =>
        {
            var clock = new FakeTimeProvider(start);
            var tracker = new UsageTracker(clock);
            await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => tracker.Record("groq", 1, 0))));
            Eq(100, tracker.TokensToday("groq"), "parallel total");
        });

        return failed;
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now += amount;
    }
}
