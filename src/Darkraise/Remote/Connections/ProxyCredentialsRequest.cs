using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

/// <summary>Asks the application for the user name and the password that a proxy wants.</summary>
/// <remarks>
/// The proxy is the one that the route was made for and never a name that a proxy sends. Show it: on the way through two
/// proxies both ask through the same code, and the login of one must not go to the other.
/// </remarks>
/// <param name="Proxy">The proxy the login is for. It is not null.</param>
/// <exception cref="ArgumentNullException"><paramref name="Proxy"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record ProxyCredentialsRequest(RemoteEndpoint Proxy)
{
    /// <summary>The proxy the login is for, as the route names it.</summary>
    public RemoteEndpoint Proxy
    {
        get;
        init => field = RequireProxy(value);
    } = RequireProxy(Proxy);

    private static RemoteEndpoint RequireProxy(RemoteEndpoint proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy, nameof(Proxy));
        return proxy;
    }
}
