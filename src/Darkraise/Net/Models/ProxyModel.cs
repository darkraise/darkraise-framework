using System.Net;

namespace Darkraise.Net.Models;

/// <summary>
/// Represents a proxy server with host and port information.
/// </summary>
public sealed class ProxyModel
{
    /// <summary>
    /// Gets or sets the proxy host address. An IPv6 address stands here without brackets.
    /// </summary>
    public required string Host { get; init; }

    /// <summary>
    /// Gets or sets the proxy port number.
    /// </summary>
    public required int Port { get; init; }

    /// <summary>
    /// Gets or sets the ping time in milliseconds (optional).
    /// </summary>
    public int? Ping { get; set; }

    private string UriHost => Host.Contains(':') && !Host.StartsWith('[') ? $"[{Host}]" : Host;

    /// <summary>
    /// Converts this proxy model to a WebProxy instance.
    /// </summary>
    public WebProxy ToWebProxy() => new(UriHost, Port);

    /// <summary>
    /// Tries to parse a proxy string in "host:port" format, an IPv6 address in brackets.
    /// Rejects private/reserved IP addresses to prevent SSRF attacks.
    /// </summary>
    /// <param name="value">The string to parse.</param>
    /// <param name="proxy">The parsed proxy model.</param>
    /// <returns>True if parsing succeeded, false otherwise.</returns>
    public static bool TryParse(string value, out ProxyModel? proxy)
    {
        proxy = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        value = value.Trim();

        string host;
        string portStr;

        if (value.StartsWith('['))
        {
            // Bracketed IPv6: [2001:db8::1]:8080
            var closing = value.IndexOf(']');
            if (closing <= 1 || closing == value.Length - 1 || value[closing + 1] != ':')
                return false;

            host = value[1..closing].Trim();
            portStr = value[(closing + 2)..].Trim();
        }
        else
        {
            var colonIndex = value.LastIndexOf(':');
            if (colonIndex <= 0 || colonIndex >= value.Length - 1)
                return false;

            host = value[..colonIndex].Trim();
            portStr = value[(colonIndex + 1)..].Trim();

            // An unbracketed IPv6 literal is ambiguous: the last colon belongs to the address,
            // not to a port. Splitting on it produced a truncated host that then bypassed the
            // private-range check entirely.
            if (host.Contains(':'))
                return false;
        }

        if (string.IsNullOrEmpty(host) || !int.TryParse(portStr, out var port) || port <= 0 || port > 65535)
            return false;

        if (IsPrivateOrReservedAddress(host))
            return false;

        proxy = new ProxyModel { Host = host, Port = port };
        return true;
    }

    /// <summary>
    /// Checks if the given host is a private, loopback, or reserved address, or <c>localhost</c> or a name below it. A dot
    /// behind the host changes nothing.
    /// Use this to validate proxy addresses and prevent SSRF attacks.
    /// </summary>
    public static bool IsPrivateOrReservedAddress(string host)
    {
        if (string.IsNullOrEmpty(host))
            return false;

        var name = host.EndsWith('.') ? host[..^1] : host;
        if (
            name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        )
            return true;

        // A zone, as in ::1%1, says only by which interface an address is reached; .NET takes no address with one for a loopback.
        if (name.Contains(':') && name.IndexOf('%') is >= 0 and var zone)
        {
            var end = name.IndexOf(']', zone);
            name = name.Remove(zone, (end < 0 ? name.Length : end) - zone);
        }

        if (!IPAddress.TryParse(name, out var ip))
            return false;

        // IPv6 loopback
        if (IPAddress.IsLoopback(ip))
            return true;

        // An IPv4 address wrapped as ::ffff:10.0.0.1 reaches the same host as 10.0.0.1, so it
        // has to be judged by the IPv4 rules rather than falling through as "some IPv6 address".
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        var bytes = ip.GetAddressBytes();

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
            return IsReservedIPv4(bytes);

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && bytes.Length == 16)
            return IsReservedIPv6(ip, bytes);

        return false;
    }

    private static bool IsReservedIPv4(byte[] bytes) =>
        bytes[0] switch
        {
            0 => true, // 0.0.0.0/8 "this network"
            10 => true, // 10.0.0.0/8 private
            127 => true, // 127.0.0.0/8 loopback
            100 => bytes[1] >= 64 && bytes[1] <= 127, // 100.64.0.0/10 carrier-grade NAT
            169 => bytes[1] == 254, // 169.254.0.0/16 link-local
            172 => bytes[1] >= 16 && bytes[1] <= 31, // 172.16.0.0/12 private
            192 => bytes[1] == 168 // 192.168.0.0/16 private
                || (bytes[1] == 0 && bytes[2] == 0) // 192.0.0.0/24 IETF protocol assignments
                || (bytes[1] == 0 && bytes[2] == 2), // 192.0.2.0/24 documentation
            198 => (bytes[1] & 0xFE) == 18 // 198.18.0.0/15 benchmarking
                || (bytes[1] == 51 && bytes[2] == 100), // 198.51.100.0/24 documentation
            203 => bytes[1] == 0 && bytes[2] == 113, // 203.0.113.0/24 documentation
            >= 224 => true, // 224.0.0.0/4 multicast and 240.0.0.0/4 reserved, incl. broadcast
            _ => false,
        };

    private static bool IsReservedIPv6(IPAddress ip, byte[] bytes)
    {
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
            return true;

        // :: (unspecified)
        if (bytes.All(b => b == 0))
            return true;

        // fc00::/7 unique local addresses — the IPv6 equivalent of the private IPv4 ranges.
        return (bytes[0] & 0xFE) == 0xFC;
    }

    /// <summary>
    /// Returns the proxy as "host:port", an IPv6 address in brackets, which <see cref="TryParse"/> reads back.
    /// </summary>
    public override string ToString() => $"{UriHost}:{Port}";
}
