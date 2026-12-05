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

var routeTests = new (string Name, Func<HttpClient, string, IServiceProvider, Task> Run)[]
{
    ("me stub returns owner and phone device caps", (h, u, _) => MeTests.MeStub(h, u)),
    ("me requires token outside mock", (h, u, _) => MeTests.MeRequiresTokenOutsideMock(h, u)),
    ("projects create list patch and error codes", ProjectTests.Projects),
    ("runs enforce caps and offline runners", RunRouteTests.CapsAndOffline),
    ("runs list supports filters and cursor", (h, u, _) => RunRouteTests.RunsListWithCursor(h, u)),
    ("runner pairing list revoke and 400", (h, u, _) => RunnerTests.PairListRevoke(h, u)),
    ("pairing lockout returns 429 with Retry-After", (h, u, _) => RunnerTests.PairingLockout(h, u)),
    ("approvals tap decision returns grant without token", ApprovalTests.TapDecision),
    ("approval errors cover 409 422 and 404", ApprovalTests.ApprovalErrors),
    ("approval PIN errors cover 403 422 and 429", (h, u, _) => ApprovalTests.PinErrors(h, u)),
    ("PIN approval cannot be approved by tap", SecurityFixTests.PinMethodCannotUseTap),
    ("allowed web origins come from configuration and never a wildcard", (_, _, _) => CorsTests.Run()),
    ("caller identity is checked, not claimed", (_, _, _) => CallerTests.Run()),
    ("grants are signed and bound to tool and arguments", (_, _, _) => GrantVerifyTests.Run()),
    ("finished runs survive a restart", async (_, _, _) => { if (await PersistenceTests.Run() > 0) throw new Exception("persistence tests failed (see FAIL lines)"); }),
    ("a wrong nonce does not cancel the approval", SecurityFixTests.WrongNonceDoesNotCancelTheApproval),
    ("parallel approvals mint exactly one grant", SecurityFixTests.ParallelApprovalsMintOneGrant),
    ("PIN lockout is per owner device and clock driven", (_, _, _) => SecurityFixTests.PinLockoutIsPerOwnerDeviceAndClockDriven()),
    ("idempotency replay and body reuse are handled", SecurityFixTests.IdempotencyReplayAndReuse),
    ("idempotency cache rules expire and scope responses", (_, _, _) => SecurityFixTests.IdempotencyResponseCacheRules()),
    ("policy is read-only and evaluate is deterministic", (h, u, _) => PolicyTests.PolicyReadAndEvaluate(h, u)),
    ("audit filters and cursor with append-only routes", AuditTests.AuditFiltersAndCursor),
    ("stop is idempotent and rejects ended runs", (h, u, _) => RunControlTests.StopRun(h, u)),
    ("undo handles snapshots and conflicts", RunControlTests.UndoRun),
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
foreach (var (name, run) in routeTests)
{
    try { await run(http, baseUrl, app.Services); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}
await app.StopAsync();
failed += await AgentRunTests.RunAll();
failed += await RunAccessTests.RunAll();
failed += await RateLimitTests.RunAll();
failed += await MemoryTests.RunAll();
failed += await HardeningTests.RunAll();
failed += await McpTests.RunAll();
failed += await McpClientTests.RunAll();
failed += await VoiceTests.RunAll();
failed += await SpeakTests.RunAll();
failed += await PreviewTests.RunAll();
failed += await FeedbackTests.RunAll();
failed += await WorkspaceViewTests.RunAll();
failed += await BuildModeTests.RunAll();
failed += await GitWiringTests.RunAll();
failed += await GitApprovalTests.RunAll();
var total = tests.Length + routeTests.Length;
Console.WriteLine($"{total - failed}/{total} passed");
return failed == 0 ? 0 : 1;
