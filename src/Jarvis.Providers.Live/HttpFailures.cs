using System.Net;

namespace Jarvis.Providers.Live;

/// <summary>Maps HTTP failures to the provider errors the router understands. Messages never contain the key, the URL query or the response body.</summary>
internal static class HttpFailures
{
    public const string AuthFailed = "auth_failed";
    public const string RateLimited = "rate_limited";

    public static ProviderException? FromStatus(string provider, HttpStatusCode status) => (int)status switch
    {
        >= 200 and < 300 => null,
        401 or 403 => new ProviderException(AuthFailed, $"{provider} rejected the API key", failover: true),
        429 => new ProviderException(RateLimited, $"{provider} rate limit reached", failover: true),
        >= 500 => new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider} is unavailable ({(int)status})", failover: true),
        _ => new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider} refused the request ({(int)status})", failover: true),
    };

    /// <summary>Wraps a network failure without echoing the inner message (it can contain the URL).</summary>
    public static ProviderException Network(string provider) =>
        new(ErrorCodes.ProviderUnavailable, $"cannot reach {provider}", failover: true);
}
