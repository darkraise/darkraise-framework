using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Remote.Connections;

/// <summary>Connects to the target itself, over TCP.</summary>
/// <remarks>
/// A host with several addresses is not held up by one that does not answer. The addresses are tried in the system's order,
/// IPv6 and IPv4 in turn, another one every 250 milliseconds, and the first to connect is used (RFC 8305). The stream is a
/// <see cref="NetworkStream"/> that owns its socket and sends each write at once.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class DirectRoute : ConnectionRoute
{
    /// <summary>Creates a route that connects over both families, from any local address.</summary>
    public DirectRoute() { }

    /// <summary>
    /// The addresses to connect to: <see cref="System.Net.Sockets.AddressFamily.InterNetwork"/> for IPv4 alone,
    /// <see cref="System.Net.Sockets.AddressFamily.InterNetworkV6"/> for IPv6 alone, or
    /// <see cref="System.Net.Sockets.AddressFamily.Unspecified"/>, the default, for both.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is another family.</exception>
    /// <exception cref="ArgumentException"><see cref="LocalAddress"/> is of the other family.</exception>
    public AddressFamily AddressFamily
    {
        get;
        init
        {
            if (value is not (AddressFamily.Unspecified or AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(AddressFamily),
                    value,
                    "AddressFamily is InterNetwork, InterNetworkV6 or, for both, Unspecified."
                );
            }

            field = value;
            RequireOneFamily(nameof(AddressFamily));
        }
    }

    /// <summary>
    /// The local address to connect from, or null, the default, for any. Only addresses of its family are connected to.
    /// </summary>
    /// <exception cref="ArgumentException">The address is not of the family <see cref="AddressFamily"/> names.</exception>
    public IPAddress? LocalAddress
    {
        get;
        init
        {
            field = value;
            RequireOneFamily(nameof(LocalAddress));
        }
    }

    // A test puts the addresses of a host here, or what goes wrong when the system looks them up.
    internal Func<string, AddressFamily, CancellationToken, Task<IPAddress[]>> LookUp { get; init; } = Dns.GetHostAddressesAsync;

    private AddressFamily Family => LocalAddress?.AddressFamily ?? AddressFamily;

    /// <inheritdoc/>
    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IPAddress[] addresses = request.Target.Address is { } literal
                ? [literal]
                : await ResolveAsync(request, cancellationToken).ConfigureAwait(false);
            return await DialAsync(request, addresses, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
        {
            throw ConnectionRouteLog.Failed(request, request.Cancelled(e, cancellationToken));
        }
        catch (RemoteException e)
        {
            ConnectionRouteLog.Failed(request, e);
            throw;
        }
    }

    private async Task<IPAddress[]> ResolveAsync(ConnectionRequest request, CancellationToken cancellationToken)
    {
        RemoteEndpoint target = request.Target;
        request.Enter(RemotePhase.Resolving, target);
        ConnectionRouteLog.Resolving(request);
        Task<IPAddress[]>? lookup = null;
        IPAddress[] addresses;
        try
        {
            // The wait looks at the token itself: on Linux and macOS nothing else does once getaddrinfo runs.
            lookup = LookUp(target.Host, Family, cancellationToken);
            addresses = await lookup.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // It runs on, and what it ends with is nobody's concern any more.
            _ = lookup?.ContinueWith(
                static abandoned => _ = abandoned.Exception,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
            throw;
        }
        catch (SocketException e)
        {
            throw Unresolved(target, e.SocketErrorCode.ToString(), isTransient: true, e);
        }
        catch (ArgumentException e)
        {
            // .NET refuses a name that no host can have, such as one of 255 characters, before it asks the system.
            throw Unresolved(target, "no host can have this name", isTransient: false, e);
        }

        if (addresses.Length == 0)
        {
            throw Unresolved(target, "it has no address of the family that is wanted", isTransient: true, null);
        }

        ConnectionRouteLog.Resolved(request, addresses);
        return addresses;
    }

    private async Task<Stream> DialAsync(ConnectionRequest request, IPAddress[] addresses, CancellationToken cancellationToken)
    {
        RemoteEndpoint target = request.Target;
        request.Enter(RemotePhase.Connecting, target);
        List<IPAddress> wanted = DirectRouteDialer.Alternate(
            Array.FindAll(addresses, address => Family == AddressFamily.Unspecified || Family == address.AddressFamily)
        );
        if (wanted.Count == 0)
        {
            throw new RemoteConnectionException(
                $"Could not connect to {target}: the route is limited to addresses of the other family.",
                isTransient: false,
                target
            )
            {
                Phase = RemotePhase.Connecting,
            };
        }

        ConnectionRouteLog.Connecting(request, wanted);
        (Socket socket, IPAddress connected) = await DirectRouteDialer
            .DialAsync(
                target,
                wanted,
                (address, token) => ConnectAsync(new IPEndPoint(address, target.Port), token),
                request.Time,
                cancellationToken
            )
            .ConfigureAwait(false);
        ConnectionRouteLog.Connected(request, connected);
        return new NetworkStream(socket, ownsSocket: true);
    }

    private async Task<Socket> ConnectAsync(IPEndPoint remote, CancellationToken cancellationToken)
    {
        var socket = new Socket(remote.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            // An IPv6 socket refuses an IPv4 address in IPv6 form, ::ffff:192.0.2.1, unless it is told to take both.
            if (remote.Address.IsIPv4MappedToIPv6)
            {
                socket.DualMode = true;
            }

            if (LocalAddress is { } local)
            {
                socket.Bind(new IPEndPoint(local, 0));
            }

            await socket.ConnectAsync(remote, cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // Whichever of the two properties is set last finds the contradiction.
    private void RequireOneFamily(string property)
    {
        if (LocalAddress is { } local && AddressFamily != AddressFamily.Unspecified && AddressFamily != local.AddressFamily)
        {
            throw new ArgumentException("LocalAddress is not of the family that AddressFamily names.", property);
        }
    }

    private static RemoteConnectionException Unresolved(
        RemoteEndpoint target,
        string reason,
        bool isTransient,
        Exception? cause
    ) =>
        new($"Could not resolve the host {target.Host}: {reason}.", isTransient, target, cause) { Phase = RemotePhase.Resolving };
}
