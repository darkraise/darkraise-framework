using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Remote;

/// <summary>The host and port a remote connection is made to.</summary>
/// <param name="Host">The host name or address literal. It is neither null nor empty.</param>
/// <param name="Port">The port, from 1 to 65535.</param>
/// <exception cref="ArgumentNullException"><paramref name="Host"/> is null.</exception>
/// <exception cref="ArgumentException"><paramref name="Host"/> is empty.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Port"/> is below 1 or above 65535.</exception>
[Experimental("DRREMOTE001")]
public sealed record RemoteEndpoint(string Host, int Port)
{
    /// <summary>The host name or address literal.</summary>
    public string Host { get; } = RequireHost(Host);

    /// <summary>The port, from 1 to 65535.</summary>
    public int Port { get; } = RequirePort(Port);

    /// <summary>
    /// Formats the endpoint as <c>host:port</c>, with an IPv6 literal in square brackets. A host already written in
    /// brackets is left as it is.
    /// </summary>
    /// <returns>The text, such as <c>example.org:22</c> or <c>[::1]:22</c>.</returns>
    public override string ToString() =>
        !Host.StartsWith('[')
        && IPAddress.TryParse(Host, out var address)
        && address.AddressFamily == AddressFamily.InterNetworkV6
            ? string.Create(CultureInfo.InvariantCulture, $"[{Host}]:{Port}")
            : string.Create(CultureInfo.InvariantCulture, $"{Host}:{Port}");

    private static string RequireHost(string host)
    {
        ArgumentException.ThrowIfNullOrEmpty(host, nameof(Host));
        return host;
    }

    private static int RequirePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1, nameof(Port));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort, nameof(Port));
        return port;
    }
}
