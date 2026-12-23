using System.Diagnostics.CodeAnalysis;
using System.Net;
using Darkraise.Logging;

namespace Darkraise.Remote.Connections;

// What the routes log, all of it at Debug: the start and the end of each step on the way to a host. A line names hosts and
// addresses and, of a failure, the exception's message, in which a proxy's words are escaped already.
[Experimental("DRREMOTE001")]
internal static class ConnectionRouteLog
{
    public static void Resolving(ConnectionRequest request)
    {
        if (IsEnabled(request))
        {
            Write(request, $"Resolving {request.Target.Host}.");
        }
    }

    public static void Resolved(ConnectionRequest request, IReadOnlyList<IPAddress> addresses)
    {
        if (IsEnabled(request))
        {
            Write(request, $"Resolved {request.Target.Host} to {string.Join(", ", addresses)}.");
        }
    }

    public static void Connecting(ConnectionRequest request, IReadOnlyList<IPAddress> addresses)
    {
        if (IsEnabled(request))
        {
            Write(request, $"Connecting to {request.Target} at {string.Join(", ", addresses)}.");
        }
    }

    public static void Connected(ConnectionRequest request, IPAddress address)
    {
        if (IsEnabled(request))
        {
            Write(request, $"Connected to {request.Target} at {address}.");
        }
    }

    public static void AskingProxy(ConnectionRequest request, RemoteEndpoint proxy)
    {
        if (IsEnabled(request))
        {
            Write(request, $"Asking the proxy {proxy} for a tunnel to {request.Target}.");
        }
    }

    public static void TunnelOpened(ConnectionRequest request, RemoteEndpoint proxy)
    {
        if (IsEnabled(request))
        {
            Write(request, $"The proxy {proxy} opened a tunnel to {request.Target}.");
        }
    }

    // Returns what it was given, for a throw. A cancellation is the caller's own doing and makes no line.
    public static Exception Failed(ConnectionRequest request, Exception failure)
    {
        if (failure is RemoteException)
        {
            Write(request, failure.Message);
        }

        return failure;
    }

    private static bool IsEnabled(ConnectionRequest request) => RemoteDiagnostics.IsEnabled(request.Logger, LogLevel.Debug);

    private static void Write(ConnectionRequest request, string message) =>
        RemoteDiagnostics.Log(request.Logger, LogLevel.Debug, message);
}
