using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Daily token counting per provider. Returns the number of failures.</summary>
internal static class UsageTrackerTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, Func<(bool Ok, string Why)> body)
        {
            var (ok, why) = body();
            if (ok) Console.WriteLine($"PASS helpers: {name}");
            else { failed++; Console.WriteLine($"FAIL helpers: {name}: {why}"); }
        }
        var noon = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        T("record and read", () =>
        {
            var u = new UsageTracker(new FakeClock(noon));
            u.Record("groq", 100, 50);
            return (u.TokensToday("groq") == 150, u.TokensToday("groq").ToString());
        });
        T("two providers are counted separately", () =>
        {
            var u = new UsageTracker(new FakeClock(noon));
            u.Record("groq", 10, 0);
            u.Record("gemini", 0, 7);
            return (u.TokensToday("groq") == 10 && u.TokensToday("gemini") == 7 && u.TokensToday("none") == 0, "totals mixed");
        });
        T("the limit is hit at the limit and not before", () =>
        {
            var u = new UsageTracker(new FakeClock(noon), new Dictionary<string, int> { ["groq"] = 100 });
            u.Record("groq", 60, 39);
            var before = u.IsOverLimit("groq");
            u.Record("groq", 1, 0);
            return (!before && u.IsOverLimit("groq"), "limit boundary wrong");
        });
        T("a provider without a limit is never over", () =>
        {
            var u = new UsageTracker(new FakeClock(noon), new Dictionary<string, int> { ["groq"] = 1 });
            u.Record("gemini", 1_000_000, 0);
            return (!u.IsOverLimit("gemini"), "no-limit provider reported over");
        });
        T("yesterday's totals do not count after UTC midnight", () =>
        {
            var clock = new FakeClock(noon);
            var u = new UsageTracker(clock, new Dictionary<string, int> { ["groq"] = 100 });
            u.Record("groq", 200, 0);
            clock.Now = new DateTimeOffset(2026, 12, 1, 0, 0, 1, TimeSpan.Zero);
            return (u.TokensToday("groq") == 0 && !u.IsOverLimit("groq"), "old day leaked");
        });
        T("negative numbers count as zero", () =>
        {
            var u = new UsageTracker(new FakeClock(noon));
            u.Record("groq", -50, 5);
            return (u.TokensToday("groq") == 5, u.TokensToday("groq").ToString());
        });
        T("100 parallel records of 1 token give exactly 100", () =>
        {
            var u = new UsageTracker(new FakeClock(noon));
            Parallel.For(0, 100, _ => u.Record("groq", 1, 0));
            return (u.TokensToday("groq") == 100, u.TokensToday("groq").ToString());
        });
        return Task.FromResult(failed);
    }
}
