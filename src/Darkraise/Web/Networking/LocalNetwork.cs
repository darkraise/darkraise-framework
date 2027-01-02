using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>Which addresses are this computer's or the local network's, where a page of the internet has no business.</summary>
internal static class LocalNetwork
{
    public static bool Contains(IPAddress address)
    {
        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out int length);
        return address.AddressFamily == AddressFamily.InterNetwork ? ContainsV4(bytes[..length]) : ContainsV6(bytes);
    }

    // localhost and the names below it, which RFC 6761 keeps for this computer.
    public static bool IsLocalhost(ReadOnlySpan<char> host)
    {
        host = host.TrimEnd('.');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets whether the way to a server cannot be read by others (the Fetch standard's trustworthy addresses).</summary>
    public static bool IsTrustworthy(WebAddress address) => address.Scheme == "https" || IsThisComputer(address.Hostname!);

    // The same for an address that may be of something else than the web.
    public static bool IsTrustworthyWeb(WebAddress address) =>
        address is { Scheme: "http" or "https", Hostname.Length: > 0 } && IsTrustworthy(address);

    // A name or number that says so by itself; nothing is looked up.
    public static bool IsThisComputer(string host) =>
        IsLocalhost(host) || IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address);

    public static bool IsLinkLocal(IPAddress address) =>
        address.IsIPv6LinkLocal
        || address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes() is [169, 254, ..];

    // Names that nobody has on the internet: those without a dot, and those under the ends that networks at home and at work use.
    public static bool IsIntranetName(ReadOnlySpan<char> host)
    {
        host = host.TrimEnd('.');
        ReadOnlySpan<char> end = host[(host.LastIndexOf('.') + 1)..];
        return end.Length == host.Length
            || host.EndsWith(".home.arpa", StringComparison.OrdinalIgnoreCase)
            || end.ToString().ToLowerInvariant() is "local" or "lan" or "internal" or "intranet" or "corp" or "home";
    }

    private static bool ContainsV4(ReadOnlySpan<byte> address) =>
        address[0] switch
        {
            0 or 10 or 127 or >= 224 => true,
            100 => address[1] is >= 64 and < 128,
            169 => address[1] == 254,
            172 => address[1] is >= 16 and < 32,
            192 => address[1] == 168 || address[1] == 0 && address[2] == 0,
            _ => false,
        };

    private static bool ContainsV6(ReadOnlySpan<byte> address)
    {
        // Unique-local fc00::/7; link-local fe80::/10 and the older site-local fec0::/10; multicast ff00::/8.
        if ((address[0] & 0xfe) == 0xfc || address[0] == 0xfe && address[1] >= 0x80 || address[0] == 0xff)
            return true;
        ulong high = BinaryPrimitives.ReadUInt64BigEndian(address);
        uint third = BinaryPrimitives.ReadUInt32BigEndian(address[8..]);
        ReadOnlySpan<byte> last = address[12..];
        // Unspecified, loopback and the old IPv4-compatible ::a.b.c.d; mapped ::ffff:a.b.c.d; translated ::ffff:0:a.b.c.d.
        if (high == 0 && third is 0 or 0xffff or 0xffff0000)
            return ContainsV4(last);
        // NAT64: the well-known prefix carries an address, and the one for local use belongs to the network it is used in.
        if (high >> 32 == 0x0064ff9b)
            return (uint)high != 0 || third != 0 || ContainsV4(last);
        // 6to4 2002:a.b.c.d::/48.
        if (high >> 48 == 0x2002)
            return ContainsV4(address[2..6]);
        // Teredo 2001:0::/32 has the client's address at its end, inverted.
        if (high >> 32 == 0x20010000)
            return ContainsV4([(byte)~last[0], (byte)~last[1], (byte)~last[2], (byte)~last[3]]);
        // ISATAP: an interface identifier made of an IPv4 address.
        return third is 0x00005efe or 0x02005efe && ContainsV4(last);
    }
}
