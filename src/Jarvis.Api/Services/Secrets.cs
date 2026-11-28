using System.Security.Cryptography;

namespace Jarvis.Api.Services;

public static class Secrets
{
    public static string Token(string prefix)
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return prefix + "_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
