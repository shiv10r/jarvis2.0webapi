using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Api.Tests;
using Jarvis.Contracts;

// Plain-assert console test runner (xunit is not approved yet; see docs/approved-deps.md).
// Exit code 0 = all passed. Replace with xunit once approved.
var tests = new (string Name, Func<HttpClient, string, Task> Run)[]
{
    ("health returns ok and environment", HealthTests.Health),
    ("contract health route", HealthTests.ContractHealth),
    ("create run returns 202 contract shape", RunTests.CreateRun),
    ("create run rejects bad body with problem+json", RunTests.CreateRunInvalid),
    ("get run returns summary and unknown is 404", RunTests.GetRun),
    ("events replay has seq 1..n", RunTests.Events),
    ("hub JoinRun replays run.status events", HubTests.JoinRunReplaysAndStreams),
};

var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", "--Jarvis:Driver=stub"]);
await app.StartAsync();
var baseUrl = app.Urls.First();
using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
int failed = 0;
foreach (var (name, run) in tests)
{
    try { await run(http, baseUrl); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}
await app.StopAsync();
failed += await AgentRunTests.RunAll();
Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed (plus the agent-run tests above)");
return failed == 0 ? 0 : 1;
