using System.Net;

namespace Darkraise.Net.Watching;

/// <summary>
/// Represents a target for ping watching.
/// </summary>
public sealed class PingTarget
{
    /// <summary>
    /// Gets or sets the hostname to ping.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>
    /// Gets or sets the IP address to ping (if already resolved).
    /// </summary>
    public IPAddress? IPAddress { get; init; }

    /// <summary>
    /// Creates a PingTarget from a hostname.
    /// </summary>
    public static PingTarget FromHost(string host) => new() { Host = host };

    /// <summary>
    /// Creates a PingTarget from an IP address.
    /// </summary>
    public static PingTarget FromAddress(IPAddress address) => new() { IPAddress = address };

    /// <summary>
    /// Creates a PingTarget from a hostname or IP address string.
    /// </summary>
    public static PingTarget Parse(string hostOrIp)
    {
        if (System.Net.IPAddress.TryParse(hostOrIp, out var address))
            return FromAddress(address);
        return FromHost(hostOrIp);
    }

    /// <summary>
    /// Gets the destination string for ping operations.
    /// </summary>
    public string GetDestination() => IPAddress?.ToString() ?? Host
        ?? throw new InvalidOperationException("No host or IP address specified.");
}
