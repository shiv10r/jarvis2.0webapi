using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

/// <summary>News sites often refuse a plain reader. The person should still get what the search feed already said, clearly labelled as that.</summary>
internal static class WebFallbackTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    private const string Feed = "<?xml version=\"1.0\"?><rss version=\"2.0\"><channel><item><title>Big storm hits coast</title>" +
        "<link>https://news.example.com/a</link><description>A large storm reached the coast on Monday, cutting power.</description></item>" +
        "<item><title>No summary here</title><link>https://news.example.com/b</link></item></channel></rss>";

    private static HttpResponseMessage Ok(string body, string type) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue(type)) };

    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS web-fallback: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL web-fallback: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();

        static async Task<IReadOnlyList<IAgentTool>> Searched(Func<HttpResponseMessage> page)
        {
            var tools = WebTools.Create(new HttpClient(new Fake(r => r.RequestUri!.Host == "www.bing.com" ? Ok(Feed, "application/rss+xml") : page())));
            await tools[0].RunAsync(J("""{"query":"storm"}"""), default);
            return tools;
        }

        await T("a blocked page gives the feed's summary and says the page was not read", async () =>
        {
            var tools = await Searched(() => new HttpResponseMessage(HttpStatusCode.Forbidden));
            var r = await tools[1].RunAsync(J("""{"url":"https://news.example.com/a"}"""), default);
            True(r.Ok && r.Output.StartsWith("The page itself could not be read (403)", StringComparison.Ordinal), r.Output);
            True(r.Output.Contains("cutting power") && r.Output.Contains("Big storm hits coast"), "summary missing: " + r.Output);
        });

        await T("a page with no readable text also falls back", async () =>
        {
            var tools = await Searched(() => Ok("<html><body><script>render()</script></body></html>", "text/html"));
            var r = await tools[1].RunAsync(J("""{"url":"https://news.example.com/a"}"""), default);
            True(r.Ok && r.Output.Contains("could not be read") && r.Output.Contains("cutting power"), r.Output);
        });

        await T("with no summary the failure stays a failure", async () =>
        {
            var tools = await Searched(() => new HttpResponseMessage(HttpStatusCode.Forbidden));
            var r = await tools[1].RunAsync(J("""{"url":"https://news.example.com/b"}"""), default);
            True(!r.Ok && r.Output == "read_failed (403)", r.Output);
        });

        await T("a refused redirect is never softened", async () =>
        {
            var tools = await Searched(() => { var m = new HttpResponseMessage(HttpStatusCode.Redirect); m.Headers.Location = new Uri("http://10.0.0.1/"); return m; });
            var r = await tools[1].RunAsync(J("""{"url":"https://news.example.com/a"}"""), default);
            True(!r.Ok && r.Output == "redirect_refused", r.Output);
        });
        return failed;
    }
}
