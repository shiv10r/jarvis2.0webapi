using System.Net;
using System.Net.Sockets;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Decides which network addresses the web tools may reach: public internet addresses only. Anything that points back at this computer or at a private
/// network (loopback, private ranges, link-local, carrier-grade NAT, multicast, documentation and benchmarking ranges, unique-local IPv6, 6to4, NAT64) is refused,
/// so a page or a model can never use the web tools to look inside the owner's network (SSRF).
/// </summary>
/// <summary>Thrown when a name resolves only to private or reserved addresses.</summary>
public sealed class BlockedAddressException() : IOException("blocked_address");

public static class HostGuard
{
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                || (b[0] == 192 && b[1] == 0 && b[2] == 2)
                || (b[0] == 198 && b[1] is 18 or 19)
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                || (b[0] == 203 && b[1] == 0 && b[2] == 113));
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal || ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Any)) return false;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xE0) != 0x20) return false;                       // only global unicast 2000::/3
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false; // documentation 2001:db8::/32
            if (b[0] == 0x20 && b[1] == 0x02) return false;                // 6to4 can hide a private IPv4 address
            return true;
        }
        return false;
    }

    /// <summary>
    /// Opens the connection itself and checks the address that is really connected to (not an earlier lookup), so a name that answers with a public
    /// address first and a private one later cannot slip through (DNS rebinding). Used as the SocketsHttpHandler connect callback.
    /// </summary>
    /// <summary>The public addresses a name resolves to. Throws BlockedAddressException when there are none (a literal private address, localhost, or a name that points inside).</summary>
    public static async Task<IPAddress[]> ResolvePublicAsync(string host, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        var allowed = addresses.Where(IsPublic).ToArray();
        if (allowed.Length == 0) throw new BlockedAddressException();
        return allowed;
    }

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var allowed = await ResolvePublicAsync(context.DnsEndPoint.Host, ct);
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }
}
