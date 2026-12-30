using System.Net;
using Darkraise.Net.Http.Internal;

namespace Darkraise.Net;

/// <summary>
/// Helper methods for DNS resolution.
/// </summary>
public static class DnsHelper
{
    /// <summary>
    /// Resolves a hostname or IP address, returning both the hostname and IP address.
    /// </summary>
    /// <param name="hostOrIp">A hostname or IP address string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A tuple containing the hostname (if resolvable) and IP address. When the lookup of an address's name fails or is
    /// cancelled, the hostname is null.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// The host name cannot be resolved, or its lookup was cancelled: the inner exception says which.
    /// </exception>
    public static Task<(string? Hostname, IPAddress Address)> ResolveAsync(
        string hostOrIp,
        CancellationToken cancellationToken = default
    ) => ResolveAsync(hostOrIp, DnsLookup.System, cancellationToken);

    internal static async Task<(string? Hostname, IPAddress Address)> ResolveAsync(
        string hostOrIp,
        DnsLookup lookup,
        CancellationToken cancellationToken
    )
    {
        if (IPAddress.TryParse(hostOrIp, out var address))
        {
            // Input is an IP address - try to resolve hostname.
            try
            {
                return (await NameOfAsync(address, lookup, cancellationToken).ConfigureAwait(false), address);
            }
            catch
            {
                return (null, address);
            }
        }
        else
        {
            // Input is a hostname - resolve to IP.
            try
            {
                var addresses = await lookup.Addresses(hostOrIp, cancellationToken).ConfigureAwait(false);
                var resolved = addresses.FirstOrDefault();
                return resolved is not null
                    ? (hostOrIp, resolved)
                    : throw new ArgumentException($"Cannot resolve host: {hostOrIp}");
            }
            catch (Exception ex) when (ex is not ArgumentException)
            {
                throw new ArgumentException($"Cannot resolve host: {hostOrIp}", ex);
            }
        }
    }

    /// <summary>
    /// Tries to resolve a hostname or IP address.
    /// </summary>
    /// <param name="hostOrIp">A hostname or IP address string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolution result, or null if resolution fails or is cancelled.</returns>
    public static Task<(string? Hostname, IPAddress Address)?> TryResolveAsync(
        string hostOrIp,
        CancellationToken cancellationToken = default
    ) => TryResolveAsync(hostOrIp, DnsLookup.System, cancellationToken);

    internal static async Task<(string? Hostname, IPAddress Address)?> TryResolveAsync(
        string hostOrIp,
        DnsLookup lookup,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ResolveAsync(hostOrIp, lookup, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves a hostname to an IP address.
    /// </summary>
    /// <param name="hostname">The hostname to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved IP address.</returns>
    /// <exception cref="ArgumentException">The hostname has no address, or is no name that can be looked up.</exception>
    /// <exception cref="System.Net.Sockets.SocketException">The lookup failed, for example because the host is unknown.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static Task<IPAddress> ResolveHostnameAsync(string hostname, CancellationToken cancellationToken = default) =>
        ResolveHostnameAsync(hostname, DnsLookup.System, cancellationToken);

    internal static async Task<IPAddress> ResolveHostnameAsync(
        string hostname,
        DnsLookup lookup,
        CancellationToken cancellationToken
    )
    {
        if (IPAddress.TryParse(hostname, out var address))
            return address;

        var addresses = await lookup.Addresses(hostname, cancellationToken).ConfigureAwait(false);
        return addresses.FirstOrDefault() ?? throw new ArgumentException($"Cannot resolve hostname: {hostname}");
    }

    /// <summary>
    /// Resolves an IP address to a hostname.
    /// </summary>
    /// <param name="address">The IP address to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved hostname, or the IP address as string if resolution fails or is cancelled.</returns>
    public static Task<string> ResolveAddressAsync(IPAddress address, CancellationToken cancellationToken = default) =>
        ResolveAddressAsync(address, DnsLookup.System, cancellationToken);

    internal static async Task<string> ResolveAddressAsync(
        IPAddress address,
        DnsLookup lookup,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await NameOfAsync(address, lookup, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return address.ToString();
        }
    }

    // The system looks at the token only before a reverse lookup begins, so the wait for it is what ends.
    private static Task<string> NameOfAsync(IPAddress address, DnsLookup lookup, CancellationToken cancellationToken) =>
        AbandonableCall.WaitAsync(lookup.Name(address, cancellationToken), cancellationToken);
}

/// <summary>
/// How addresses and names are looked up: by the system, or as a test says.
/// </summary>
internal sealed record DnsLookup(
    Func<string, CancellationToken, Task<IPAddress[]>> Addresses,
    Func<IPAddress, CancellationToken, Task<string>> Name
)
{
    public static readonly DnsLookup System = new(
        Dns.GetHostAddressesAsync,
        async (address, token) => (await Dns.GetHostEntryAsync(address.ToString(), token).ConfigureAwait(false)).HostName
    );
}
