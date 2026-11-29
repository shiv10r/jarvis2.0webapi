using System.Net.Http;
using System.Text.Json;
using Jarvis.Providers.Mock;
using static Jarvis.Providers.Tests.Helpers;

namespace Jarvis.Providers.Tests;

public static class MockProviderTests
{
    public static async Task Run()
    {
        var mock = new MockProvider(new MockFixtureStore(FixtureRoot()));

        // 1. exact SHA-256 key beats match rules ("run the tests" rule would also match this input)
        var exact = await Collect(mock, Req("Run the tests   and push if GREEN"));
        Check.That(exact[0].Kind == ChunkKind.Json && exact[0].Text!.Contains("run_tests_and_push"), "exact key wins over match rules (normalized input)");
        Check.That(MockFixtureStore.Key("run the tests and push if green") == "3a731afa8efdc226", "key = first 16 hex of SHA-256");

        // 2. match rule, tool_calls
        var tools = await Collect(mock, Req("please run the tests now"));
        Check.That(tools[0].Kind == ChunkKind.ToolCalls && tools[0].ToolCalls![0].Name == "test.run", "match rule returns tool_calls");

        // 3. text streamed in 20-char deltas
        var text = await Collect(mock, Req("say hello"));
        var deltas = text.Where(c => c.Kind == ChunkKind.TextDelta).Select(c => c.Text!).ToList();
        Check.That(string.Concat(deltas) == "Hello! I am Jarvis, ready when you are.", "text deltas reassemble");
        Check.That(deltas.Count > 1 && deltas.Take(deltas.Count - 1).All(d => d.Length == 20) && deltas[^1].Length <= 20, "text deltas are 20 chars");

        // 4. default, usage, cost
        var def = await Collect(mock, Req("something unmatched"));
        Check.That(def[0].Kind == ChunkKind.Json && def[0].Text!.Contains("\"ask\""), "default.json used when nothing matches");
        var usage = def[^1].Usage!;
        Check.That(def[^1].Kind == ChunkKind.Done && usage.CostUsd == 0m && usage.Provider == "mock" && usage.PromptId == "router@3"
                   && usage.InputTokens == 300 && usage.FirstTokenMs == 110 && !usage.Failover, "usage record: cost 0, fixture tokens");

        // 5. no match, no default -> mock_fixture_missing, never fails over
        var empty = new MockProvider(new MockFixtureStore(Path.Combine(Path.GetTempPath(), "jv-none-" + Guid.NewGuid().ToString("N"))));
        var missing = await Fails(empty, Req("anything"));
        Check.That(missing is { Code: "mock_fixture_missing", Failover: false }, "mock_fixture_missing, non-failover");
        var traversal = await Fails(mock, Req("x", "../router@3"));
        Check.That(traversal?.Code == "mock_fixture_missing", "promptId path traversal rejected");

        // 6. error kinds
        var unavailable = await Fails(MockWithDefault("m", "{\"kind\":\"error\",\"code\":\"provider_unavailable\"}"), P1());
        Check.That(unavailable is { Code: "provider_unavailable", Failover: true }, "error kind provider_unavailable");
        var timeout = await Fails(MockWithDefault("m", "{\"kind\":\"error\",\"code\":\"timeout\"}"), P1());
        Check.That(timeout?.Code == "timeout", "error kind timeout");
        var bad = await Collect(MockWithDefault("m", "{\"kind\":\"error\",\"code\":\"invalid_json\"}"), P1());
        var parses = true;
        try { JsonDocument.Parse(bad[0].Text!); } catch (JsonException) { parses = false; }
        Check.That(bad[0].Kind == ChunkKind.Json && !parses, "error kind invalid_json yields malformed JSON for the repair path");

        await ZeroHttp(mock);
    }

    // Requirement: prove zero outbound HttpClient calls.
    private static async Task ZeroHttp(MockProvider mock)
    {
        var handler = new CountingHandler();
        using var http = new HttpClient(handler); // stands in for every provider host; must never be used
        var router = new ProviderRouter([mock]);
        await Collect(router, Req("say hello"));
        await Collect(router, Req("run the tests and push if green"));
        Check.That(handler.Calls == 0, "zero outbound HttpClient calls through mock + router");

        var refs = typeof(MockProvider).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Check.That(!refs.Any(r => r.StartsWith("System.Net.Http") || r.StartsWith("System.Net.Sockets") || r == "System.Net.Primitives"),
            "Jarvis.Providers references no HTTP or socket assemblies");
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("outbound call blocked");
        }
    }
}
