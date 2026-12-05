using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

/// <summary>A real run that commits: the card shows the branch and the changes, and an approval only covers what its own card showed. Needs git on PATH.</summary>
internal static class GitApprovalTests
{
    private const string Args = """{"message":"Fix it","paths":["a.txt"]}""";

    /// <summary>Asks for the same git.commit in every run, then answers once it has the result.</summary>
    private sealed class Committer : ILlmProvider
    {
        public string Name => "committer";

        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            if (r.Messages[^1].Role == "tool") yield return new ProviderChunk(ChunkKind.TextDelta, Text: "ok");
            else yield return new ProviderChunk(ChunkKind.ToolCalls, ToolCalls: [new ToolCall("git.commit", JsonDocument.Parse(Args).RootElement.Clone())]);
        }
    }

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, Func<HttpClient, string, Task> body)
        {
            var ws = Path.Combine(Path.GetTempPath(), "jarvis-gitapproval-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(ws);
            try
            {
                Git(ws, "init", "-q");
                Git(ws, "symbolic-ref", "HEAD", "refs/heads/main");
                foreach (var (k, v) in new[] { ("user.name", "Tester"), ("user.email", "t@example.com"), ("core.autocrlf", "false") }) Git(ws, "config", k, v);
                File.WriteAllText(Path.Combine(ws, "a.txt"), "one\n");
                Git(ws, "add", "a.txt");
                Git(ws, "commit", "-q", "-m", "first");
                File.WriteAllText(Path.Combine(ws, "a.txt"), "one\nshown line\npassword=hunter2hunter2\n");

                var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={ws}", "--Jarvis:EnableWeb=false", "--Jarvis:EnableGitTools=true"],
                    s => s.AddSingleton<ILlmProvider>(new Committer()));
                await app.StartAsync();
                try
                {
                    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
                    await body(http, ws);
                }
                finally { await app.StopAsync(); await app.DisposeAsync(); }
                Console.WriteLine($"PASS git-approval: {name}");
            }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL git-approval: {name}: {e.Message}"); }
            finally { Remove(ws); }
        }

        try { Git(Path.GetTempPath(), "--version"); }
        catch (System.ComponentModel.Win32Exception) { Console.WriteLine("SKIP git-approval: git is not on PATH"); return 0; }

        await T("the card shows branch, counts and a masked diff; approving it commits", async (http, ws) =>
        {
            var run = await StartAsync(http);
            var card = await ApprovalAsync(http, run);
            var plan = card.GetProperty("preview").GetProperty("plan").GetString()!;
            True(plan.Contains("Branch: jarvis/fix-it (new, from main)") && plan.Contains("a.txt  +2 -0") && plan.Contains("+shown line"), plan);
            True(!card.GetRawText().Contains("hunter2"), "a secret reached the card");
            True(card.GetProperty("preview").GetProperty("args").GetString() == Args, "args stay exactly as bound to the grant");
            var result = await ApproveAsync(http, run, card);
            True(result.GetProperty("ok").GetBoolean(), result.GetRawText());
            True(Git(ws, "symbolic-ref", "--short", "HEAD") == "jarvis/fix-it", "branch");
        });

        await T("a file changed after the card was shown is not committed", async (http, ws) =>
        {
            var run = await StartAsync(http);
            var card = await ApprovalAsync(http, run);
            File.WriteAllText(Path.Combine(ws, "a.txt"), "one\nnever shown\n");
            var result = await ApproveAsync(http, run, card);
            True(!result.GetProperty("ok").GetBoolean() && result.GetProperty("resultSummary").GetString()!.Contains("plan_changed"), result.GetRawText());
            True(Git(ws, "rev-list", "--count", "--all") == "1" && Git(ws, "symbolic-ref", "--short", "HEAD") == "main", "nothing committed");
        });

        await T("another run's newer card does not widen an older approval", async (http, ws) =>
        {
            var first = await StartAsync(http);
            var oldCard = await ApprovalAsync(http, first);
            File.WriteAllText(Path.Combine(ws, "a.txt"), "one\nonly on the second card\n");
            var second = await StartAsync(http);
            await ApprovalAsync(http, second);
            var result = await ApproveAsync(http, first, oldCard);
            True(!result.GetProperty("ok").GetBoolean() && result.GetProperty("resultSummary").GetString()!.Contains("plan_changed"), result.GetRawText());
            True(Git(ws, "rev-list", "--count", "--all") == "1", "nothing committed");
            await http.PostAsJsonAsync($"/api/v1/runs/{second}/stop", new { reason = "button" });
        });

        return failed;
    }

    private static void True(bool v, string what) { if (!v) throw new Exception(what); }

    private static async Task<string> StartAsync(HttpClient http)
    {
        using var res = await http.PostAsJsonAsync("/api/v1/runs", new { mode = "ask", input = new { kind = "text", text = "commit it" } });
        True((int)res.StatusCode == 202, "create " + (int)res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("runId").GetString()!;
    }

    /// <summary>The data of the first event of the run that matches, waiting up to 40 seconds.</summary>
    private static async Task<JsonElement> EventAsync(HttpClient http, string run, Func<string, JsonElement, bool> match)
    {
        for (var i = 0; i < 400; i++)
        {
            var page = await http.GetFromJsonAsync<JsonElement>($"/api/v1/runs/{run}/events");
            foreach (var e in page.GetProperty("items").EnumerateArray())
                if (match(e.GetProperty("type").GetString()!, e.GetProperty("data"))) return e.GetProperty("data").Clone();
            await Task.Delay(100);
        }
        throw new Exception("the event never came");
    }

    private static Task<JsonElement> ApprovalAsync(HttpClient http, string run) => EventAsync(http, run, (type, _) => type == "approval.requested");

    private static async Task<JsonElement> ApproveAsync(HttpClient http, string run, JsonElement card)
    {
        using var res = await http.PostAsJsonAsync($"/api/v1/approvals/{card.GetProperty("approvalId").GetString()}/decision",
            new { decision = "approve", nonce = card.GetProperty("nonce").GetString(), proof = new { method = "tap" } });
        True((int)res.StatusCode == 200, "decision " + (int)res.StatusCode);
        return await EventAsync(http, run, (type, d) => type == "tool.call" && d.GetProperty("phase").GetString() == "finished");
    }

    private static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        True(p.ExitCode == 0, "git " + string.Join(' ', args));
        return output.Trim();
    }

    private static void Remove(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                File.SetAttributes(f, FileAttributes.Normal); // git marks its object files read only
            Directory.Delete(dir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a leftover temp folder is harmless */ }
    }
}
