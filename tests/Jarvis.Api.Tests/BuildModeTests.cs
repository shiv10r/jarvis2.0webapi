using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

/// <summary>Build mode over HTTP with a scripted model: plan, approval, coding, checks, review, events, and continuing a failed run.</summary>
internal static class BuildModeTests
{
    private const string Plan = """{"summary":"a tiny site","tasks":[{"title":"Home","detail":"home page","files":["site/index.html"]},{"title":"About","detail":"about page","files":["site/about.html"]}]}""";

    /// <summary>Answers by prompt id. The coder writes the task's file, then says it is done.</summary>
    private sealed class Model : ILlmProvider
    {
        public string Review = """{"approved":true,"issues":[]}""";
        public bool ReviewCrashes;
        public string? PlanText;
        public string Name => "scripted";

        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new ProviderChunk(ChunkKind.Done, Usage: new UsageRecord("scripted", "m", r.PromptId, 10, 5, 0m, 2, 1, false));
            if (r.PromptId.StartsWith("workflow.planner")) yield return new ProviderChunk(ChunkKind.TextDelta, Text: PlanText ?? Plan);
            else if (r.PromptId.StartsWith("workflow.reviewer") && ReviewCrashes) throw new IOException("disk went away");
            else if (r.PromptId.StartsWith("workflow.reviewer")) yield return new ProviderChunk(ChunkKind.TextDelta, Text: Review);
            else if (r.Messages.Any(m => m.Role == "tool")) yield return new ProviderChunk(ChunkKind.TextDelta, Text: "written");
            else
            {
                var task = r.Messages.Last(m => m.Role == "user").Content;
                var path = task.Contains("about.html") ? "site/about.html" : "site/index.html";
                var args = JsonSerializer.SerializeToElement(new { path, content = "<h1>ok</h1>" });
                yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("fs.write", args)]);
            }
        }
    }

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS build-mode: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL build-mode: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        var ws = Path.Combine(Path.GetTempPath(), "jarvis-build-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        var model = new Model();
        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={ws}", "--Jarvis:EnableWeb=false", "--Jarvis:Build:ConfirmPlan=true"],
            s => { s.AddSingleton<ILlmProvider>(model); s.AddSingleton(new Jarvis.Api.Services.WorkflowModel(model)); });
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        async Task<string> Start()
        {
            using var res = await http.PostAsJsonAsync("/api/v1/runs", new { mode = "build", input = new { kind = "text", text = "make a tiny site" } });
            True((int)res.StatusCode == 202, "create " + (int)res.StatusCode);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("runId").GetString()!;
        }

        // Polls the stored events, answering the plan approval, until the run ends.
        async Task<List<(string Type, JsonElement Data)>> Finish(string runId, string decision)
        {
            var answered = new HashSet<string>();
            for (var i = 0; i < 400; i++)
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync($"/api/v1/runs/{runId}/events"));
                var events = doc.RootElement.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("type").GetString()!, e.GetProperty("data").Clone())).ToList();
                foreach (var ask in events.Where(e => e.Item1 == "approval.requested" && answered.Add(e.Item2.GetProperty("approvalId").GetString()!)))
                {
                    using var res = await http.PostAsJsonAsync($"/api/v1/approvals/{ask.Item2.GetProperty("approvalId").GetString()}/decision",
                        new { decision, nonce = ask.Item2.GetProperty("nonce").GetString(), proof = new { method = "tap" } });
                    True((int)res.StatusCode == 200, "decision " + (int)res.StatusCode);
                }
                if (events.Any(e => e.Item1 == "run.status" && e.Item2.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled")) return events;
                await Task.Delay(25);
            }
            throw new TimeoutException("the run did not end");
        }

        static string Status(List<(string Type, JsonElement Data)> ev) => ev.Last(e => e.Type == "run.status").Data.GetProperty("status").GetString()!;

        try
        {
            await T("an approved plan builds every file, reports each task and answers once", async () =>
            {
                var ev = await Finish(await Start(), "approve");
                True(Status(ev) == "succeeded", "status " + Status(ev));
                True(ev.Count(e => e.Type == "plan.proposed") == 1, "one plan");
                True(File.Exists(Path.Combine(ws, "site", "index.html")) && File.Exists(Path.Combine(ws, "site", "about.html")), "files");
                var done = ev.Where(e => e.Type == "plan.step.updated" && e.Data.GetProperty("status").GetString() == "succeeded" && e.Data.GetProperty("stepId").GetString()!.StartsWith("task_")).Select(e => e.Data.GetProperty("stepId").GetString()).ToList();
                True(done.SequenceEqual(["task_0", "task_1"]), "tasks " + string.Join(",", done));
                True(ev.Count(e => e.Type == "reply.final") == 1, "one final answer");
            });

            await T("a refused plan writes nothing", async () =>
            {
                Directory.Delete(Path.Combine(ws, "site"), true);
                var ev = await Finish(await Start(), "deny");
                True(Status(ev) == "cancelled", "status " + Status(ev));
                True(!Directory.Exists(Path.Combine(ws, "site")), "nothing written");
            });

            await T("a run the reviewer rejects fails, and can be continued once the cause is gone", async () =>
            {
                model.Review = """{"approved":false,"issues":["no heading text"]}""";
                var first = await Start();
                var ev = await Finish(first, "approve");
                True(Status(ev) == "failed", "status " + Status(ev));
                True(ev.Count(e => e.Type == "approval.requested") == 1, "rewriting its own file after a review asked again");
                True(ev.Any(e => e.Type == "error" && e.Data.GetProperty("message").GetString()!.Contains("no heading text")), "reason shown");
                var last = ev.Last(e => e.Type == "plan.step.updated" && e.Data.GetProperty("stepId").GetString() == "task_0").Data;
                True(last.GetProperty("status").GetString() == "failed" && last.GetProperty("error").GetProperty("message").GetString()!.Contains("no heading text"), "the task never showed as failed: " + last);
                model.Review = """{"approved":true,"issues":[]}""";
                using var res = await http.PostAsync($"/api/v1/runs/{first}/retry", null);
                True((int)res.StatusCode == 202, "retry " + (int)res.StatusCode);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var again = await Finish(doc.RootElement.GetProperty("runId").GetString()!, "approve");
                True(Status(again) == "succeeded", "second status " + Status(again));
                True(!again.Any(e => e.Type == "approval.requested" && e.Data.GetProperty("preview").GetProperty("tool").GetString() == "workflow.plan"),
                    "the approved plan is not asked about again");
            });

            await T("undo takes a written file back, newest first, and refuses a file changed since", async () =>
            {
                if (Directory.Exists(Path.Combine(ws, "site"))) Directory.Delete(Path.Combine(ws, "site"), true);
                var run = await Start();
                var ev = await Finish(run, "approve");
                True(ev.Count(e => e.Type == "plan.step.updated" && e.Data.GetProperty("phase").GetString() == "write") == 2, "two undo points");
                var about = Path.Combine(ws, "site", "about.html");
                using var first = await http.PostAsJsonAsync($"/api/v1/runs/{run}/undo", new { });
                True((int)first.StatusCode == 202 && !File.Exists(about), "newest write undone " + (int)first.StatusCode);
                File.WriteAllText(Path.Combine(ws, "site", "index.html"), "edited by the person");
                using var second = await http.PostAsJsonAsync($"/api/v1/runs/{run}/undo", new { });
                True((int)second.StatusCode == 409, "a changed file was not protected " + (int)second.StatusCode);
                True(File.ReadAllText(Path.Combine(ws, "site", "index.html")) == "edited by the person", "the edit was lost");
            });

            await T("the usage report shows calls by role, and only the owner may read it", async () =>
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync("/api/v1/usage"));
                var roles = doc.RootElement.GetProperty("byRole").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();
                True(roles.Contains("workflow.planner") && roles.Contains("workflow.coder") && roles.Contains("workflow.reviewer"), string.Join(",", roles));
                True(doc.RootElement.GetProperty("total").GetProperty("calls").GetInt32() > 0, "no calls");
                using var demo = new HttpRequestMessage(HttpMethod.Get, "/api/v1/usage");
                demo.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "demo");
                using var res = await http.SendAsync(demo);
                True((int)res.StatusCode is 401 or 403, "demo " + (int)res.StatusCode);
            });

            await T("remembered notes can be listed and deleted by the owner only", async () =>
            {
                var book = app.Services.GetRequiredService<Jarvis.AgentLoop.Tools.MemoryBook>();
                var me = JsonDocument.Parse(await http.GetStringAsync("/api/v1/me")).RootElement.GetProperty("user").GetProperty("id").GetString()!;
                var note = book.Remember(me, "the demo server is heron")!;
                True((await http.GetStringAsync("/api/v1/memory")).Contains("heron"), "listed");
                using var demo = new HttpRequestMessage(HttpMethod.Get, "/api/v1/memory");
                demo.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "demo");
                using var denied = await http.SendAsync(demo);
                True((int)denied.StatusCode is 401 or 403, "demo " + (int)denied.StatusCode);
                using var gone = await http.DeleteAsync("/api/v1/memory/" + note.Id);
                using var again = await http.DeleteAsync("/api/v1/memory/" + note.Id);
                True((int)gone.StatusCode == 204 && (int)again.StatusCode == 404, "delete " + (int)gone.StatusCode + " " + (int)again.StatusCode);
            });

            await T("stop while a plan waits: the cancel reaches the live connection, in order", async () =>
            {
                var run = await Start();
                using var live = await HubReader.JoinAsync(http.BaseAddress!, run);
                await live.UntilAsync(e => e.Type == "approval.requested");
                using var res = await http.PostAsJsonAsync($"/api/v1/runs/{run}/stop", new { reason = "button" });
                True((int)res.StatusCode == 202, "stop " + (int)res.StatusCode);
                await live.UntilAsync(e => e.Type == "run.status" && e.Data.GetProperty("status").GetString() == "cancelled");
                var seqs = live.Events.Select(e => e.Seq).Distinct().ToList();
                True(live.Events.Select(e => e.Seq).Zip(live.Events.Select(e => e.Seq).Skip(1)).All(p => p.Second >= p.First), "pushed out of order: " + string.Join(",", live.Events.Select(e => e.Seq)));
                using var again = await http.PostAsync($"/api/v1/runs/{run}/retry", null);
                True((int)again.StatusCode == 202, "a stopped plan could not be continued " + (int)again.StatusCode);
                using var doc = JsonDocument.Parse(await again.Content.ReadAsStringAsync());
                var next = await Finish(doc.RootElement.GetProperty("runId").GetString()!, "approve");
                True(Status(next) == "succeeded", "continued run " + Status(next) + " " + string.Join(" | ", next.Where(e => e.Type == "error").Select(e => e.Data.ToString())));
            });

            await T("a run cut off by a restart can be continued by the person who started it only", async () =>
            {
                var store = app.Services.GetRequiredService<Jarvis.AgentLoop.Workflows.IWorkflowStore>();
                var me = JsonDocument.Parse(await http.GetStringAsync("/api/v1/me")).RootElement.GetProperty("user").GetProperty("id").GetString()!;
                var mine = Jarvis.AgentLoop.Workflows.WorkflowState.New("run_lost1", "make a tiny site");
                mine.Owner = me;
                var theirs = Jarvis.AgentLoop.Workflows.WorkflowState.New("run_lost2", "make a tiny site");
                theirs.Owner = "usr_someone_else";
                store.Save(mine); store.Save(theirs);
                using var refused = await http.PostAsync("/api/v1/runs/run_lost2/retry", null);
                True((int)refused.StatusCode == 404, "another person's run " + (int)refused.StatusCode);
                using var ok = await http.PostAsync("/api/v1/runs/run_lost1/retry", null);
                True((int)ok.StatusCode == 202, "own run " + (int)ok.StatusCode);
                using var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
                await Finish(doc.RootElement.GetProperty("runId").GetString()!, "approve");
            });

            await T("an unexpected crash closes the task as failed, and the build can be continued", async () =>
            {
                model.ReviewCrashes = true;
                var run = await Start();
                var ev = await Finish(run, "approve");
                model.ReviewCrashes = false;
                True(Status(ev) == "failed", "status " + Status(ev));
                var last = ev.Last(e => e.Type == "plan.step.updated" && e.Data.GetProperty("stepId").GetString() == "task_0").Data;
                True(last.GetProperty("status").GetString() == "failed", "the task was left running: " + last);
                using var res = await http.PostAsync($"/api/v1/runs/{run}/retry", null);
                True((int)res.StatusCode == 202, "retry " + (int)res.StatusCode);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                await Finish(doc.RootElement.GetProperty("runId").GetString()!, "approve");
            });

            await T("a greeting in Build mode is answered: no plan, no approval, no file", async () =>
            {
                var before = Directory.EnumerateFiles(ws, "*", SearchOption.AllDirectories).Count();
                model.PlanText = """{"summary":"greeting","tasks":[],"reply":"Hi! What would you like to build?"}""";
                try
                {
                    var ev = await Finish(await Start(), "approve");
                    True(Status(ev) == "succeeded", "status " + Status(ev));
                    True(ev.Single(e => e.Type == "reply.final").Data.GetProperty("markdown").GetString() == "Hi! What would you like to build?", "reply");
                    True(!ev.Any(e => e.Type is "plan.proposed" or "approval.requested" or "plan.step.updated"), "a plan or approval was shown");
                    True(Directory.EnumerateFiles(ws, "*", SearchOption.AllDirectories).Count() == before, "a file was written");
                }
                finally { model.PlanText = null; }
            });

            await T("a page Jarvis made earlier can be updated without asking, but a page the person edited asks", async () =>
            {
                if (Directory.Exists(Path.Combine(ws, "site"))) Directory.Delete(Path.Combine(ws, "site"), true);
                var first = await Finish(await Start(), "approve"); // writes site/index.html and site/about.html
                True(Status(first) == "succeeded", "first build " + Status(first));
                int FileAsks(List<(string Type, JsonElement Data)> ev) => ev.Count(e => e.Type == "approval.requested" && e.Data.GetProperty("preview").GetProperty("tool").GetString() == "fs.write");
                var again = await Finish(await Start(), "approve"); // a new run, no shared conversation
                True(Status(again) == "succeeded" && FileAsks(again) == 0, "it asked " + FileAsks(again) + " time(s) to update its own, untouched files");
                File.WriteAllText(Path.Combine(ws, "site", "about.html"), "<h1>my own edit</h1>");
                var edited = await Finish(await Start(), "approve");
                True(FileAsks(edited) == 1, "only the edited file should ask, it asked " + FileAsks(edited) + " time(s)");
            });

            await T("by default a multi-step plan just runs: it is shown, but nothing asks", async () =>
            {
                var ws2 = Path.Combine(Path.GetTempPath(), "jarvis-build2-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(ws2);
                var plain = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={ws2}", "--Jarvis:EnableWeb=false"],
                    s => { s.AddSingleton<ILlmProvider>(model); s.AddSingleton(new Jarvis.Api.Services.WorkflowModel(model)); });
                await plain.StartAsync();
                try
                {
                    using var client = new HttpClient { BaseAddress = new Uri(plain.Urls.First()) };
                    using var created = await client.PostAsJsonAsync("/api/v1/runs", new { mode = "build", input = new { kind = "text", text = "make a tiny site" } });
                    using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                    var id = doc.RootElement.GetProperty("runId").GetString()!;
                    List<(string Type, JsonElement Data)> ev = [];
                    for (var i = 0; i < 400; i++)
                    {
                        using var page = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/runs/{id}/events"));
                        ev = page.RootElement.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("type").GetString()!, e.GetProperty("data").Clone())).ToList();
                        if (ev.Any(e => e.Item1 == "run.status" && e.Item2.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled")) break;
                        await Task.Delay(25);
                    }
                    True(Status(ev) == "succeeded", "status " + Status(ev));
                    True(ev.Count(e => e.Type == "plan.proposed") == 1, "the plan should still be shown");
                    True(!ev.Any(e => e.Type == "approval.requested"), "something asked for approval");
                    True(File.Exists(Path.Combine(ws2, "site", "index.html")) && File.Exists(Path.Combine(ws2, "site", "about.html")), "files");
                }
                finally { await plain.StopAsync(); try { Directory.Delete(ws2, true); } catch (IOException) { } }
            });

            await T("only a failed or stopped build run can be continued", async () =>
            {
                using var missing = await http.PostAsync("/api/v1/runs/run_nope/retry", null);
                True((int)missing.StatusCode == 404, "missing " + (int)missing.StatusCode);
                var ok = await Start();
                await Finish(ok, "approve");
                using var done = await http.PostAsync($"/api/v1/runs/{ok}/retry", null);
                True((int)done.StatusCode == 409, "succeeded run " + (int)done.StatusCode);
            });
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(ws, true); } catch (IOException) { }
        }
        return failed;
    }
}
