using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh;

/// <summary>Reaches a host through another SSH server, as <c>ssh -J</c> does.</summary>
/// <remarks>
/// <para>
/// The jump host opens a connection to the target and passes the bytes on. It sees who talks to whom and how much, and nothing
/// else: the connection to the target is a whole one of its own inside the tunnel, with its own check of the host's key and its
/// own login, both made from here. The jump host looks the target's name up, so <c>localhost</c> is the jump host itself. A
/// Telnet or raw TCP session may use it too. It goes in clear from the jump host to its target, and nothing checks who the target
/// is.
/// </para>
/// <para>
/// There are two kinds. A route over an <see cref="SshConnection"/> shares it with whatever else uses it, and never closes it. A
/// route over <see cref="SshConnectionOptions"/> connects to the jump host for each connection anew and closes that connection
/// with it. The <see cref="SshConnectionOptions.Route"/> of these options may be another jump route, and so on:
/// <see cref="RemoteLimits.MaxJumpHosts"/> of the target's options is how many jump hosts there may be. The options of each jump
/// host are checked before anything is sent, like those of the target.
/// </para>
/// <para>
/// A connect copies the options of the jump hosts together with those of the target when it begins. So an
/// <see cref="SshReconnectingConnection"/> goes the same way at every attempt, whatever has become of the objects since its first
/// connect. That holds behind the <c>Via</c> of a proxy route too. Into a <see cref="ConnectionRoute"/> of the application's own
/// the module cannot look: a jump route inside one reads its options at each attempt.
/// </para>
/// <para>
/// While a jump host is connected, the target's <see cref="SshConnectionOptions.ConnectTimeout"/> stands and that of the jump
/// host's own options runs. The phases of that connect go to the <see cref="SshConnectionOptions.Progress"/> of the jump host's
/// options, so one object in the options of all hosts is told of the whole way.
/// </para>
/// <para>
/// A failure of a jump host's own connect comes out as it is, and its <see cref="RemoteException.Endpoint"/> names that host. A
/// jump host that does not reach the target, or does not allow it, is a <see cref="RemoteConnectionException"/> about the target
/// with the <see cref="SshChannelException"/> inside. When the connection to a jump host is lost later, the one to the target
/// ends with the same exception.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshJumpRoute : ConnectionRoute
{
    // One of the two is set.
    private readonly SshConnection? _shared;
    private readonly SshConnectionOptions? _options;

    /// <summary>Creates a route over a connection that is there already.</summary>
    /// <param name="jumpHost">
    /// The connection to the jump host. It stays the caller's, who keeps it open for as long as connections run through it. A
    /// connection that has ended does not come back, so this kind of route is not for an <see cref="SshReconnectingConnection"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="jumpHost"/> is null.</exception>
    public SshJumpRoute(SshConnection jumpHost)
    {
        ArgumentNullException.ThrowIfNull(jumpHost);
        _shared = jumpHost;
    }

    /// <summary>Creates a route that connects to the jump host by itself.</summary>
    /// <param name="jumpHost">
    /// Where the jump host is, and how to log in there. Each connect through the route uses what the options hold when it
    /// begins, and the attempts of an <see cref="SshReconnectingConnection"/> use what they held at its first connect.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="jumpHost"/> is null.</exception>
    public SshJumpRoute(SshConnectionOptions jumpHost)
    {
        ArgumentNullException.ThrowIfNull(jumpHost);
        _options = jumpHost;
    }

    // How the route connects to its jump host, for the check of a chain. Null when it shares a connection.
    internal SshConnectionOptions? JumpHost => _options;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value in the jump host's options is not allowed.</exception>
    /// <exception cref="InvalidOperationException">
    /// A callback gave another number of answers than the jump host asked for.
    /// </exception>
    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_options is null)
        {
            return await OpenTunnelAsync(_shared!, request, cancellationToken).ConfigureAwait(false);
        }

        SshConnection jump = await ConnectAsync(_options, request, cancellationToken).ConfigureAwait(false);
        try
        {
            Stream tunnel = await OpenTunnelAsync(jump, request, cancellationToken).ConfigureAwait(false);
            return new SshJumpRouteStream(tunnel, jump);
        }
        catch
        {
            await jump.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // The clock of the target's connect stands meanwhile, for the jump host has one of its own, and its verifier and its login
    // may ask a person.
    private static async Task<SshConnection> ConnectAsync(
        SshConnectionOptions options,
        ConnectionRequest request,
        CancellationToken cancellationToken
    )
    {
        request.Deadline?.Pause();
        try
        {
            return await SshConnection.ConnectAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
        {
            throw request.Cancelled(e, cancellationToken);
        }
        finally
        {
            request.Deadline?.Resume();
        }
    }

    private async Task<Stream> OpenTunnelAsync(SshConnection jump, ConnectionRequest request, CancellationToken cancellationToken)
    {
        request.Enter(RemotePhase.Connecting, request.Target);
        try
        {
            return await jump.OpenTcpAsync(request.Target, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
        {
            throw request.Cancelled(e, cancellationToken);
        }
        catch (SshChannelException e)
        {
            throw Unreachable(jump, request, e.Message, e.IsTransient, e);
        }
        catch (Exception e) when (_shared is not null && e is RemoteException or ObjectDisposedException)
        {
            // It does not come back, and nobody here can make another one.
            throw Unreachable(jump, request, "The connection to it has ended.", isTransient: false, e);
        }
    }

    private static RemoteConnectionException Unreachable(
        SshConnection jump,
        ConnectionRequest request,
        string why,
        bool isTransient,
        Exception cause
    ) =>
        new(
            $"{request.Target} cannot be reached through the jump host {jump.Endpoint}. {why}",
            isTransient,
            request.Target,
            cause
        )
        {
            Phase = RemotePhase.Connecting,
        };
}
