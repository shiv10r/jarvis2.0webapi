using System.Runtime.CompilerServices;
using System.Text;

namespace Jarvis.Providers.Live;

/// <summary>Reads a server-sent-events body and yields the payload of every "data:" line (without the prefix). Stops at "[DONE]".</summary>
public static class SseReader
{
    public static async IAsyncEnumerable<string> DataLines(Stream body, [EnumeratorCancellation] CancellationToken ct)
    {
        using var reader = new StreamReader(body, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) yield break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line[5..].TrimStart();
            if (payload == "[DONE]") yield break;
            if (payload.Length > 0) yield return payload;
        }
    }
}
