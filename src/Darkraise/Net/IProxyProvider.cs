using Darkraise.Net.Models;

namespace Darkraise.Net;

/// <summary>
/// Interface for proxy providers that fetch proxies from various sources.
/// </summary>
public interface IProxyProvider
{
    /// <summary>
    /// Gets the unique name of this provider.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Fetches proxies from this provider.
    /// </summary>
    Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default);
}
