using System.Net;

namespace Darkraise.Net.Models;

/// <summary>
/// Represents a proxy server with host and port information.
/// </summary>
public sealed class ProxyModel
{
    /// <summary>
    /// Gets or sets the proxy host address.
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

    /// <summary>
    /// Converts this proxy model to a WebProxy instance.
    /// </summary>
    public WebProxy ToWebProxy() => new(Host, Port);

    /// <summary>
    /// Tries to parse a proxy string in "host:port" format.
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

        var colonIndex = value.LastIndexOf(':');
        if (colonIndex <= 0 || colonIndex >= value.Length - 1)
            return false;

        var host = value[..colonIndex].Trim();
        var portStr = value[(colonIndex + 1)..].Trim();

        if (string.IsNullOrEmpty(host) || !int.TryParse(portStr, out var port) || port <= 0 || port > 65535)
            return false;

        if (IsPrivateOrReservedAddress(host))
            return false;

        proxy = new ProxyModel { Host = host, Port = port };
        return true;
    }

    /// <summary>
    /// Checks if the given host is a private, loopback, or reserved address.
    /// Use this to validate proxy addresses and prevent SSRF attacks.
    /// </summary>
    public static bool IsPrivateOrReservedAddress(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!IPAddress.TryParse(host, out var ip))
            return false;

        // IPv6 loopback
        if (IPAddress.IsLoopback(ip))
            return true;

        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
        {
            // 0.0.0.0
            if (bytes[0] == 0)
                return true;
            // 10.0.0.0/8
            if (bytes[0] == 10)
                return true;
            // 127.0.0.0/8
            if (bytes[0] == 127)
                return true;
            // 169.254.0.0/16 (link-local)
            if (bytes[0] == 169 && bytes[1] == 254)
                return true;
            // 172.16.0.0/12
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                return true;
            // 192.168.0.0/16
            if (bytes[0] == 192 && bytes[1] == 168)
                return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override string ToString() => $"{Host}:{Port}";
}
