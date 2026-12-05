using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

internal static class RagSearchTests
{
    private const string Token = "test-token-0123456789";

    private sealed class Down : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new HttpRequestException("down");
    }

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS rag-search: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL rag-search: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }
        static JsonElement Q(string q) => JsonSerializer.SerializeToElement(new { query = q });

        var root = Path.Combine(Path.GetTempPath(), "jarvis-rag-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "setup.md"), "# Setup\n\nThe server listens on port 7401 after the start script.\n");
        File.WriteAllText(Path.Combine(root, ".env"), "SECRET_TOKEN=donotsend\n");
        var ws = new Workspace(root);

        await T("only a service on this computer is accepted", () =>
        {
            foreach (var bad in new[] { "http://example.com", "https://10.0.0.5:7410", "http://127.0.0.1.evil.test", "file:///c:/x", "nonsense", "" })
                True(RagSearchTool.TryCreate(ws, bad, Token, new HttpClient()) is null, "accepted " + bad);
            True(RagSearchTool.TryCreate(ws, "http://127.0.0.1:7410", "", new HttpClient()) is null, "no token");
            True(RagSearchTool.TryCreate(ws, "http://localhost:7410", Token, new HttpClient()) is not null, "localhost refused");
            return Task.CompletedTask;
        });

        await T("when the service is down the built-in keyword search answers", async () =>
        {
            var tool = RagSearchTool.TryCreate(ws, "http://127.0.0.1:9", Token, new HttpClient(new Down()))!;
            var result = await tool.RunAsync(Q("which port does the server listen on"), default);
            True(result.Ok && result.Output.Contains("7401") && result.Output.Contains("setup.md"), result.Output);
            True(tool.Spec.Name == "docs.search" && tool.Tier == "T0", "same name and tier as the built-in tool");
        });

        var service = FindService();
        if (service is null) { Console.WriteLine("PASS rag-search: (real service skipped: ai-service not found)"); return failed; }
        using var process = Process.Start(new ProcessStartInfo("python", "-u -m jarvis_ai.server --port 0")
        {
            WorkingDirectory = service, RedirectStandardOutput = true, UseShellExecute = false, Environment = { ["JARVIS_RAG_TOKEN"] = Token },
        })!;
        try
        {
            var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)) ?? "";
            var url = line[line.IndexOf("http://", StringComparison.Ordinal)..].Trim();

            await T("against the real service: files are indexed, passages are cited, secrets are not sent", async () =>
            {
                var tool = RagSearchTool.TryCreate(ws, url, Token, new HttpClient())!;
                var result = await tool.RunAsync(Q("which port does the server listen on"), default);
                True(result.Ok && result.Output.Contains("[1] setup.md") && result.Output.Contains("7401"), result.Output);
                var secret = await tool.RunAsync(Q("what is the secret token donotsend"), default);
                True(!secret.Output.Contains("donotsend"), "a secret file was indexed");
            });

            await T("a changed or deleted file is re-indexed before the next search", async () =>
            {
                var tool = RagSearchTool.TryCreate(ws, url, Token, new HttpClient())!;
                await tool.RunAsync(Q("which port does the server listen on"), default);
                File.WriteAllText(Path.Combine(root, "setup.md"), "# Setup\n\nThe server listens on port 9000 after the start script.\n");
                var changed = await tool.RunAsync(Q("which port does the server listen on"), default);
                True(changed.Output.Contains("9000") && !changed.Output.Contains("7401"), changed.Output);
                File.Delete(Path.Combine(root, "setup.md"));
                var gone = await tool.RunAsync(Q("which port does the server listen on"), default);
                True(!gone.Output.Contains("9000"), "a deleted file is still searchable");
            });

            await T("code is searched by function and the passage is named after it", async () =>
            {
                File.WriteAllText(Path.Combine(root, "cart.py"), "def total_price(lines):\n    return sum(l.price for l in lines)\n\n\ndef greet(name):\n    return 'hi ' + name\n");
                var tool = RagSearchTool.TryCreate(ws, url, Token, new HttpClient())!;
                var result = await tool.RunAsync(Q("how is the total price of the lines computed"), default);
                True(result.Output.Contains("cart.py (total_price)"), result.Output);
            });

            await T("a question the documents cannot answer says so", async () =>
            {
                File.WriteAllText(Path.Combine(root, "other.md"), "# Notes\n\nThe office plants are watered on Fridays.\n");
                var tool = RagSearchTool.TryCreate(ws, url, Token, new HttpClient())!;
                var result = await tool.RunAsync(Q("what is the refund policy for annual subscriptions"), default);
                True(result.Output.StartsWith("The documents do not answer this", StringComparison.Ordinal), result.Output);
            });
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
        return failed;
    }

    private static string? FindService()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "ai-service", "jarvis_ai"))) dir = dir.Parent;
        return dir is null ? null : Path.Combine(dir.FullName, "ai-service");
    }
}
