using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Jarvis.Providers;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Read-only web research, built so it can only READ and can only go where the search sent it.
///  - web.search: asks one fixed public news index (Bing News RSS) for a short topic and returns a few headlines with their links.
///  - web.read: reads ONE page, and only a link that this run's web.search returned. A model (or a page that tricks it) cannot make Jarvis fetch an arbitrary address,
///    so nothing can be sent out inside a URL.
/// Limits: https only, no cookies, no login headers, GET only, public internet addresses only (checked again at connect time), redirects checked one by one,
/// text and HTML only (no downloads, nothing is saved), 300 KB read, 6,000 characters returned, a time limit, and at most 8 web calls per run.
/// Page text is untrusted: the loop wraps every tool result as data, and the system prompt forbids following instructions found in it.
/// </summary>
public static class WebTools
{
    public const int MaxCallsPerRun = 8;
    public const int MaxReadBytes = 300_000;
    public const int MaxReturnChars = 6_000;
    public const int MaxResults = 8;
    private const string SearchHost = "www.bing.com";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    /// <summary>A client that refuses private addresses at connect time, never follows redirects by itself, keeps no cookies and sends no credentials.</summary>
    public static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = HostGuard.ConnectAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    }) { Timeout = Timeout };

    /// <summary>One set of tools per run: the list of readable links lives in it and is gone when the run ends.</summary>
    public static IReadOnlyList<IAgentTool> Create(HttpClient http, string searchBase = "https://" + SearchHost, TimeSpan? timeout = null)
    {
        var state = new State { Timeout = timeout ?? WebTools.Timeout };
        return [new Search(http, state, searchBase), new Read(http, state)];
    }

    private sealed class State
    {
        public readonly HashSet<string> Allowed = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Summaries = new(StringComparer.Ordinal); // what the feed said about each link
        public int Calls;
        public TimeSpan Timeout;
    }

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static string Plain(string? s, int max)
    {
        var t = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return t.Length > max ? t[..max] + "…" : t;
    }

    /// <summary>The one form of a link that is stored and compared: https, a plain host, the default port, no login part and no fragment.</summary>
    public static string? Normalize(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2000) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo) || u.Port != 443 || string.IsNullOrEmpty(u.Host)) return null;
        if (IPAddress.TryParse(u.Host.Trim('[', ']'), out _)) return null; // a link must name a site, never a raw address
        return new UriBuilder(u) { Fragment = "" }.Uri.AbsoluteUri;
    }

    private sealed class Search(HttpClient http, State state, string baseUrl) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("web.search", "Search recent news on the web for a short topic (read only). Returns a few headlines with links; use web.read on a returned link to read it.",
            """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}""");
        public string Tier => "T0";

        public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken outer)
        {
            var ct = outer;
            var query = Plain(Str(args, "query"), 200);
            if (query.Length == 0) return new(false, "query_required");
            if (query.Length > 120) return new(false, "query_too_long");
            if (!LooksLikeATopic(query)) return new(false, "query_not_a_topic: use a short topic in plain words, not data, code or a path");
            if (Interlocked.Increment(ref state.Calls) > MaxCallsPerRun) return new(false, "web_limit: at most 8 web calls per request");
            var url = $"{baseUrl.TrimEnd('/')}/news/search?q={Uri.EscapeDataString(query)}&format=rss";
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(state.Timeout); // one limit over connecting, headers AND the body: a page that trickles bytes cannot hold the run
            ct = limit.Token;
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Get, url);
                msg.Headers.TryAddWithoutValidation("Accept", "application/rss+xml,application/xml,text/xml");
                using var res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!res.IsSuccessStatusCode) return new(false, $"search_failed ({(int)res.StatusCode})");
                var body = await ReadLimitedAsync(res, 600_000, ct);
                // A feed from the internet is untrusted: no DTDs, no external entities, a size limit.
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 700_000 };
                using var reader = XmlReader.Create(new StringReader(body), settings);
                var items = XDocument.Load(reader).Descendants("item").ToList();
                var sb = new StringBuilder("Search: \"" + query + "\"\n"); // the query is shown, so what left the computer is visible in the timeline and the audit
                var i = 0;
                foreach (var item in items)
                {
                    if (i >= MaxResults) break;
                    var link = Normalize(UpgradeToHttps(RealLink(item.Element("link")?.Value)));
                    if (link is null) continue;
                    state.Allowed.Add(link);
                    var summary = HtmlText.Extract(item.Element("description")?.Value ?? "", 600).Text;
                    if (summary.Length > 0) state.Summaries[link] = Plain(item.Element("title")?.Value, 160) + "\n" + summary;
                    var title = Plain(item.Element("title")?.Value, 160);
                    var source = Plain(item.Elements().FirstOrDefault(e => e.Name.LocalName == "Source")?.Value, 60);
                    var date = Plain(item.Element("pubDate")?.Value, 32);
                    sb.Append(++i).Append(". ").Append(title).Append(" (").Append(source.Length > 0 ? source : new Uri(link).Host).Append(date.Length > 0 ? ", " + date : "").Append(")\n   ").Append(link).Append('\n');
                }
                return new(true, i == 0 ? $"Search: \"{query}\"\nNo news found for that topic." : sb.ToString().TrimEnd());
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested && !outer.IsCancellationRequested) { return new(false, "search_timed_out"); }
            catch (Exception e) when (e is HttpRequestException or XmlException or IOException) { return new(false, "search_unavailable"); }
        }

        /// <summary>The feed wraps each article link in the search engine's own click-through address; the real article address is inside its "url" parameter.</summary>
        private static string? RealLink(string? link)
        {
            if (string.IsNullOrWhiteSpace(link) || !Uri.TryCreate(link.Trim(), UriKind.Absolute, out var u)) return null;
            if (!u.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase)) return link;
            return System.Web.HttpUtility.ParseQueryString(u.Query)["url"];
        }

        private static string? UpgradeToHttps(string? raw) =>
            raw is not null && raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "https://" + raw["http://".Length..] : raw; // plain http links are tried over https, never over http
    }

    private sealed class Read(HttpClient http, State state) : IAgentTool
    {
        public ToolSpec Spec { get; } = new("web.read", "Read one web page as plain text (read only). The url must be a link returned by web.search in this conversation turn.",
            """{"type":"object","properties":{"url":{"type":"string"}},"required":["url"]}""");
        public string Tier => "T0";

        public async Task<ToolResult> RunAsync(JsonElement args, CancellationToken outer)
        {
            var url = Normalize(Str(args, "url"));
            if (url is null) return new(false, "url_invalid: only https links from web.search can be read");
            if (!state.Allowed.Contains(url)) return new(false, "not_from_search: read only links that web.search returned");
            if (Interlocked.Increment(ref state.Calls) > MaxCallsPerRun) return new(false, "web_limit: at most 8 web calls per request");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(outer);
            limit.CancelAfter(state.Timeout); // one limit over every redirect hop AND the body
            var ct = limit.Token;
            try
            {
                var current = url;
                for (var hop = 0; hop <= 3; hop++)
                {
                    using var msg = new HttpRequestMessage(HttpMethod.Get, current);
                    msg.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,text/plain;q=0.9");
                    msg.Headers.TryAddWithoutValidation("User-Agent", "JarvisReader/1.0 (read-only)");
                    using var res = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
                    if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } loc)
                    {
                        // Every redirect target goes through the same rules: https, a named site, the default port, and a public address (checked when connecting).
                        var next = Normalize(new Uri(new Uri(current), loc).AbsoluteUri);
                        if (next is null) return new(false, "redirect_refused");
                        current = next;
                        continue;
                    }
                    if (!res.IsSuccessStatusCode) return Fallback(url, ((int)res.StatusCode).ToString(), $"read_failed ({(int)res.StatusCode})");
                    var type = res.Content.Headers.ContentType?.MediaType ?? "";
                    if (!(type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type == "application/xhtml+xml")) return new(false, "unsupported_type: only text and web pages can be read, nothing is downloaded");
                    var html = await ReadLimitedAsync(res, MaxReadBytes, ct);
                    var (title, text) = type.Contains("html", StringComparison.OrdinalIgnoreCase) || type == "application/xhtml+xml" ? HtmlText.Extract(html, MaxReturnChars) : ("", Plain(html, MaxReturnChars));
                    if (text.Length == 0 && Fallback(url, "no readable text", "") is { Ok: true } summarised) return summarised;
                    return new(true, (title.Length > 0 ? "Title: " + title + "\n\n" : "") + (text.Length > 0 ? text : "(the page has no readable text)"));
                }
                return new(false, "too_many_redirects");
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested && !outer.IsCancellationRequested) { return Fallback(url, "timed out", "read_timed_out"); }
            catch (Exception e) when (HasBlockedAddress(e)) { return new(false, "blocked_address: that site resolves to a private address"); }
            catch (Exception e) when (e is HttpRequestException or IOException or UriFormatException) { return Fallback(url, "unavailable", "read_unavailable"); }
        }

        /// <summary>Only for a page that could not be fetched or held no text; a refused address or redirect stays a plain refusal.</summary>
        private ToolResult Fallback(string url, string why, string failure) => state.Summaries.TryGetValue(url, out var summary)
            ? new(true, $"The page itself could not be read ({why}). This is only what the search feed said about it, not the article:\n\n{summary}")
            : new(false, failure);
    }

    /// <summary>The connection layer wraps what the address guard throws, so look through the whole chain.</summary>
    private static bool HasBlockedAddress(Exception? e)
    {
        for (var depth = 0; e is not null && depth < 8; depth++, e = e.InnerException) if (e is BlockedAddressException) return true;
        return false;
    }

    /// <summary>A topic is a few plain words. Data, code, paths, tokens and long unbroken strings are refused, so the search cannot be used to carry workspace content out.</summary>
    public static bool LooksLikeATopic(string query)
    {
        if (query.IndexOfAny(new[] { '=', '{', '}', ';', '/', '\\', '@', '<', '>', '|', '\"' }) >= 0) return false;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is >= 1 and <= 12 && words.All(w => w.Length <= 24);
    }

    /// <summary>Reads at most maxBytes of a response body and ignores the rest (a huge or endless response can never fill memory).</summary>
    private static async Task<string> ReadLimitedAsync(HttpResponseMessage res, int maxBytes, CancellationToken ct)
    {
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[Math.Min(maxBytes, 16 * 1024)];
        using var ms = new MemoryStream();
        int n;
        while (ms.Length < maxBytes && (n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maxBytes - ms.Length)), ct)) > 0) ms.Write(buffer, 0, n);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
