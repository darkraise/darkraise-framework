using System.Net;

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
    /// <returns>A tuple containing the hostname (if resolvable) and IP address.</returns>
    /// <exception cref="ArgumentException">Thrown if the host cannot be resolved.</exception>
    public static async Task<(string? Hostname, IPAddress Address)> ResolveAsync(
        string hostOrIp,
        CancellationToken cancellationToken = default
    )
    {
        if (IPAddress.TryParse(hostOrIp, out var address))
        {
            // Input is an IP address - try to resolve hostname.
            try
            {
                // Fix #10: Forward the cancellationToken so callers can cancel a slow
                // reverse-DNS lookup instead of being forced to wait for the OS timeout.
                var entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken);
                return (entry.HostName, address);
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
                var addresses = await Dns.GetHostAddressesAsync(hostOrIp, cancellationToken);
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
    /// <returns>The resolution result, or null if resolution fails.</returns>
    public static async Task<(string? Hostname, IPAddress Address)?> TryResolveAsync(
        string hostOrIp,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await ResolveAsync(hostOrIp, cancellationToken);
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
    /// <exception cref="ArgumentException">Thrown if resolution fails.</exception>
    public static async Task<IPAddress> ResolveHostnameAsync(string hostname, CancellationToken cancellationToken = default)
    {
        if (IPAddress.TryParse(hostname, out var address))
            return address;

        var addresses = await Dns.GetHostAddressesAsync(hostname, cancellationToken);
        return addresses.FirstOrDefault() ?? throw new ArgumentException($"Cannot resolve hostname: {hostname}");
    }

    /// <summary>
    /// Resolves an IP address to a hostname.
    /// </summary>
    /// <param name="address">The IP address to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved hostname, or the IP address as string if resolution fails.</returns>
    public static async Task<string> ResolveAddressAsync(IPAddress address, CancellationToken cancellationToken = default)
    {
        try
        {
            // Fix #10: Forward the cancellationToken.
            var entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken);
            return entry.HostName;
        }
        catch
        {
            return address.ToString();
        }
    }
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
