using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jarvis.Api;
using Jarvis.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Jarvis.Api.Tests;

/// <summary>The git tools are offered to the model only when Jarvis:EnableGitTools is true, and never to a demo caller.</summary>
internal static class GitWiringTests
{
    /// <summary>Records the tool names it is offered and answers at once.</summary>
    private sealed class Recorder : ILlmProvider
    {
        private readonly TaskCompletionSource<string[]> offered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string[]> Offered => offered.Task;
        public string Name => "recorder";

        public async IAsyncEnumerable<ProviderChunk> StreamAsync(ProviderRequest r, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            offered.TrySetResult(r.Tools?.Select(t => t.Name).ToArray() ?? []);
            yield return new ProviderChunk(ChunkKind.TextDelta, Text: "ok");
        }
    }

    private static async Task<string[]> OfferedAsync(bool demo, params string[] settings)
    {
        var ws = Path.Combine(Path.GetTempPath(), "jarvis-gitwire-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        var model = new Recorder();
        var app = JarvisApp.Build(["--urls", "http://127.0.0.1:0", $"--Jarvis:WorkspaceRoot={ws}", "--Jarvis:EnableWeb=false", .. settings],
            s => s.AddSingleton<ILlmProvider>(model));
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs") { Content = JsonContent.Create(new { mode = "ask", input = new { kind = "text", text = "hello" } }) };
            if (demo) req.Headers.Add("Authorization", "Bearer demo");
            using var res = await http.SendAsync(req);
            if ((int)res.StatusCode != 202) throw new Exception("create " + (int)res.StatusCode);
            return await model.Offered.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            Directory.Delete(ws, true);
        }
    }

    public static async Task<int> RunAll()
    {
        var failed = 0;
        async Task T(string name, bool wanted, bool demo, params string[] settings)
        {
            try
            {
                var git = (await OfferedAsync(demo, settings)).Where(n => n.StartsWith("git.", StringComparison.Ordinal)).ToList();
                var ok = wanted ? string.Join(',', git) == "git.status,git.diff,git.log,git.commit" : git.Count == 0;
                if (!ok) throw new Exception("offered: " + string.Join(',', git));
                Console.WriteLine($"PASS git-wiring: {name}");
            }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL git-wiring: {name}: {e.Message}"); }
        }

        await T("off by default", wanted: false, demo: false);
        await T("offered when switched on", wanted: true, demo: false, "--Jarvis:EnableGitTools=true");
        await T("never offered to a demo caller", wanted: false, demo: true, "--Jarvis:EnableGitTools=true");
        return failed;
    }
}
