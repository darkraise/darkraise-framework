using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

/// <summary>A way to reach a host. It opens the stream that a connection runs over.</summary>
/// <remarks>
/// <para>
/// A route holds no state of a connect, so one object serves any number of connects at once. Routes nest: a proxy route
/// reaches its proxy through another route.
/// </para>
/// <para>
/// An application may derive its own. <see cref="OpenAsync"/> then returns a stream that takes one read and one write at the
/// same time, whose pending read and write end when their token is cancelled or the stream is disposed. It throws a
/// <see cref="RemoteException"/> when the target cannot be reached, and leaves nothing open when it throws. It reports each
/// phase it enters to <see cref="ConnectionRequest.Progress"/>, from which a connect that runs out of time also knows what it
/// was doing.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public abstract class ConnectionRoute
{
    /// <summary>Creates the route.</summary>
    protected ConnectionRoute() { }

    /// <summary>The route that connects to the target itself, over IPv6 or IPv4, whichever connects first.</summary>
    public static ConnectionRoute Direct { get; } = new DirectRoute();

    /// <summary>Opens a stream to <see cref="ConnectionRequest.Target"/>.</summary>
    /// <param name="request">The target, and what the connect it belongs to brings along.</param>
    /// <param name="cancellationToken">Cancels the attempt. It has no effect on a stream that was returned.</param>
    /// <returns>The stream. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="RemoteException">
    /// The target could not be reached. A <see cref="RemoteConnectionException"/> names the phase that failed. A
    /// <see cref="RemoteAuthenticationException"/> is a proxy that did not take the login, and names it as its endpoint.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default);
}
