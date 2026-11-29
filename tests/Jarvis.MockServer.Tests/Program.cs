using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Jarvis.MockServer;
using Jarvis.MockServer.Tests;

var app = MockServerApp.Build(url: "http://127.0.0.1:0");
await app.StartAsync();
var baseUrl = app.Urls.First();
using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

var tests = new (string Name, Func<Task> Run)[]
{
    ("health returns ok mock", async () => {
        var res = await http.GetAsync("/api/v1/health");
        Check.Equal(200, (int)res.StatusCode, "status");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Check.Equal("mock", doc.RootElement.GetProperty("environment").GetString(), "env");
    }),
    ("ask-simple plays in order", async () => {
        var events = await ScenarioTests.PlayScenario(http, baseUrl, "ask-simple");
        ScenarioTests.AssertSeq(events);
        ScenarioTests.AssertTypes(events, "run.status","voice.state","route.result","run.status","reply.delta","reply.delta","voice.state","reply.final","usage","voice.state","run.status");
    }),
    ("code-tests-fail-then-push approve", async () => {
        var events = await ScenarioTests.PlayScenario(http, baseUrl, "code-tests-fail-then-push", approve: "apr_7Q");
        ScenarioTests.AssertSeq(events);
        ScenarioTests.AssertContains(events, "approval.resolved", e => e.GetProperty("data").GetProperty("status").GetString() == "approved");
        ScenarioTests.AssertLastStatus(events, "succeeded");
    }),
    ("approval-denied branch", async () => {
        var events = await ScenarioTests.PlayScenario(http, baseUrl, "approval-denied", deny: "apr_7Q");
        ScenarioTests.AssertSeq(events);
        ScenarioTests.AssertContains(events, "approval.resolved", e => e.GetProperty("data").GetProperty("status").GetString() == "denied");
        ScenarioTests.AssertLastStatus(events, "succeeded");
    }),
    ("approval-expired branch", async () => {
        var events = await ScenarioTests.PlayScenario(http, baseUrl, "approval-expired", timeoutApproval: "apr_7Q");
        ScenarioTests.AssertSeq(events);
        ScenarioTests.AssertContains(events, "approval.resolved", e => e.GetProperty("data").GetProperty("status").GetString() == "expired");
        ScenarioTests.AssertLastStatus(events, "failed");
    }),
    ("stop-mid-run cancels", async () => {
        var events = await ScenarioTests.PlayScenario(http, baseUrl, "stop-mid-run", stopAfterType: "runner.output");
        ScenarioTests.AssertSeq(events);
        ScenarioTests.AssertContains(events, "tool.call", e => e.GetProperty("data").GetProperty("phase").GetString() == "cancelled");
        ScenarioTests.AssertLastStatus(events, "cancelled");
    }),
    ("delete-bulk-count rejects wrong count", async () => {
        await ScenarioTests.PlayDeleteReject(http, baseUrl);
    }),
};

int failed = 0;
foreach (var (name, run) in tests)
{
    try { await run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}

await app.StopAsync();
Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed");
return failed == 0 ? 0 : 1;
