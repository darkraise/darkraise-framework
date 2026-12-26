using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// A connection to an SSH server, with the host's key checked and the user logged in. Shells, commands, subsystems, tunnels and
/// forwards open on it, side by side.
/// </summary>
/// <remarks>
/// <para>
/// Every member may be called from any thread, beside others. A call that is cancelled leaves the connection as it was.
/// </para>
/// <para>
/// Servers limit the sessions of one connection, which are its shells, commands and subsystems. OpenSSH allows ten at a time
/// (<c>MaxSessions</c>), and one counts until shortly after it has closed. One too many is refused with an
/// <see cref="SshChannelException"/>, which is transient with OpenSSH: the same call may succeed once another session has
/// ended. Whoever needs more sessions makes another connection. Tunnels do not count.
/// </para>
/// <para>
/// The connection belongs to whoever made it, and what is opened on it to whoever opened it. Disposing the connection ends
/// everything on it. What was opened on it, and what still waits, throws a <see cref="RemoteConnectionException"/> that says so
/// and is not transient; the connection's own members throw an <see cref="ObjectDisposedException"/> from then on. A
/// connection that breaks ends everything on it with its cause. It does not connect again by itself, which is what
/// <see cref="SshReconnectingConnection"/> is for, and connections are not shared or kept behind the application's back.
/// </para>
/// <para>
/// Once the connection was lost, every call that opens something throws the exception that ended it, and so does the start of
/// a forward. Its <see cref="RemoteException.IsTransient"/> speaks of a new connect then and not of the same call: only after an
/// <see cref="SshChannelException"/> can the same call succeed on this connection.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshConnection : IAsyncDisposable
{
    private readonly SshTransport _transport;
    private readonly SshChannelMultiplexer _channels;
    private readonly SshAgentForwarder _agents;
    private readonly ForwardSet _forwards;

    // Behind the forwards, whose ports whoever has waited for the end may use.
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _isDisposed;

    // `forwards` is attached here and detached at the end. Null makes a set of the connection's own, which ends with it.
    private SshConnection(
        SshTransport transport,
        SshChannelMultiplexer channels,
        SshAgentForwarder agents,
        ForwardSet? forwards,
        SshConnectionInfo info
    )
    {
        _transport = transport;
        _channels = channels;
        _agents = agents;
        _forwards = forwards ?? new ForwardSet(transport.Logger, transport.Time, retryDelay: null);
        Info = info;
        _forwards.Attach(channels);

        // This outlives the connect, so it does not carry the async locals of its caller along.
        ThreadPool.UnsafeQueueUserWorkItem(
            static started => _ = started.Connection.FollowAsync(started.OwnsForwards),
            (Connection: this, OwnsForwards: forwards is null),
            preferLocal: false
        );
    }

    /// <summary>The host's key, the algorithms and how the user was logged in.</summary>
    public SshConnectionInfo Info { get; }

    /// <summary>
    /// Completes when the connection was disposed. When it ended in any other way, the task faults with the
    /// <see cref="RemoteException"/> that is the cause, whose <see cref="RemoteException.IsTransient"/> says whether connecting
    /// again may help. Its forwards listen no more by then. An application that does not wait for it need not look at it.
    /// </summary>
    public Task Closed => _closed.Task;

    /// <summary>
    /// The forwards that were added and not disposed, in the order in which they were added, as of this moment.
    /// </summary>
    public IReadOnlyList<SshForward> Forwards => _forwards.Snapshot();

    // True once it is decided that the connection ends, which is before its channels fail and before Closed completes.
    internal bool HasEnded => _transport.HasEnded;

    // Whether the application had disposed it by the time it closed, whatever its link had ended with by then. Set before Closed
    // completes.
    internal bool WasDisposed { get; private set; }

    // For Sftp, which may name neither the channels nor the transport.
    internal RemoteEndpoint Endpoint => _transport.Endpoint;

    internal RemoteLimits Limits => _transport.Limits;

    internal ISimpleLogger? Logger => _transport.Logger;

    internal TimeProvider Time => _transport.Time;

    /// <summary>Connects to a host, checks its key and logs the user in.</summary>
    /// <remarks>
    /// The callbacks in the options run on the flow of the connect, one at a time and on whatever thread that is. What one of
    /// them throws comes out of the connect unchanged. When the caller cancels or the connection ends, the connect fails without
    /// waiting for them. A connect that fails leaves nothing open.
    /// </remarks>
    /// <param name="options">Where to connect to, as whom, and how. They are copied.</param>
    /// <param name="cancellationToken">
    /// Cancels the connect. It has no effect on the connection once that has been returned.
    /// </param>
    /// <returns>The connection. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A value in the options is not allowed, and the message starts with its name; or the user name, a password or an answer is
    /// too long for a message, which holds 32,768 bytes. The options of the jump hosts on the way count too, and the message then
    /// starts with <c>Route</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A callback gave another number of answers than the server asked for.
    /// </exception>
    /// <exception cref="ObjectDisposedException">A key or a secret in the options is disposed.</exception>
    /// <exception cref="RemoteConnectionException">
    /// The host, a proxy or a jump host could not be reached, or the connection was lost, in the login too when the server had
    /// refused nothing by then and no password or typed answer was waiting for its verdict. <see cref="RemoteConnectionException.Phase"/> says when that was.
    /// </exception>
    /// <exception cref="RemoteTimeoutException">
    /// <see cref="SshConnectionOptions.ConnectTimeout"/> or <see cref="SshConnectionOptions.AuthenticationTimeout"/> ran out. The
    /// exception names the phase and the endpoint, which may be a proxy. When the server had refused a way to log in before the
    /// second of them ran out, it is an <see cref="SshAuthenticationException"/> instead.
    /// </exception>
    /// <exception cref="SshAlgorithmException">
    /// The two sides have no algorithm in common that both may use, or the host's RSA key is too short.
    /// <see cref="SshAlgorithmException.LegacyWouldHelp"/> says whether <see cref="SshAlgorithms.Legacy"/> holds what the server
    /// needs. The connect does not try that by itself.
    /// </exception>
    /// <exception cref="RemoteProtocolException">The server broke the protocol or passed a limit.</exception>
    /// <exception cref="SshHostKeyException">The host's key was not accepted.</exception>
    /// <exception cref="SshAuthenticationException">
    /// The user could not be logged in, or the connection or the time ran out after the server had refused something. The
    /// exception lists the attempts.
    /// </exception>
    /// <exception cref="RemoteAuthenticationException">
    /// A proxy did not take the login that the route has for it. <see cref="RemoteException.Endpoint"/> is the proxy.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static Task<SshConnection> ConnectAsync(SshConnectionOptions options, CancellationToken cancellationToken = default) =>
        ConnectAsync(options, forwards: null, cancellationToken);

    // The same with the forwards of a connection that comes again after a loss. They are attached to this one once the user is
    // logged in and detached at its end, and stay whoever made the set's.
    internal static async Task<SshConnection> ConnectAsync(
        SshConnectionOptions options,
        ForwardSet? forwards,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        SshConnectionOptions settings = options.Copy();
        RemoteEndpoint endpoint = settings.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        SshTransport transport = await ConnectTransportAsync(settings, endpoint, cancellationToken).ConfigureAwait(false);
        try
        {
            var channels = new SshChannelMultiplexer(transport);
            var agents = new SshAgentForwarder(transport, channels);
            var login = new SshAuthenticationOptions
            {
                UserName = settings.UserName,
                Methods = settings.Authentication,
                RoundTripTimeout = settings.AuthenticationTimeout,
                Banner = settings.Banner,
            };
            RemoteDiagnostics.Report(settings.Progress, RemotePhase.Authentication, endpoint);
            SshAuthenticationResult result = await SshAuthenticator
                .AuthenticateAsync(transport, login, channels, cancellationToken)
                .ConfigureAwait(false);
            return new SshConnection(transport, channels, agents, forwards, new SshConnectionInfo(transport.Info, result));
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Opens a terminal with the user's login shell, or another program, in it.</summary>
    /// <param name="options">The terminal and what runs in it, or null for the login shell in a terminal of 80 by 24.</param>
    /// <param name="cancellationToken">Cancels the call, which then closes what it had opened.</param>
    /// <returns>The shell. The caller disposes it.</returns>
    /// <exception cref="ArgumentException">A value in the options is not allowed. The message starts with its name.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SshShellOptions.ForwardAgent"/> is another one than that of a session which is open on this connection.
    /// </exception>
    /// <exception cref="SshChannelException">
    /// The server refused the terminal, the program or the session, of which OpenSSH allows ten at a time on one connection. One
    /// counts until shortly after it has closed.
    /// </exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SshShell> OpenShellAsync(SshShellOptions? options = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        SshSessionStart start = SshSessionStart.Shell(options ?? new SshShellOptions());
        return new SshShell(await OpenSessionAsync(start, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Starts a command and returns while it runs. <see cref="RunCommandAsync"/> is the shorter way to one whose result alone is
    /// of interest.
    /// </summary>
    /// <param name="command">
    /// The command line. The server hands it to the user's shell, which splits it into words, so what comes from elsewhere has to
    /// be quoted for that shell. It is not logged, but others on the host may see it in the list of processes.
    /// </param>
    /// <param name="options">The variables and the terminal of the command, or null for none.</param>
    /// <param name="cancellationToken">
    /// Cancels the call, which then closes what it had opened. A command that was started may go on.
    /// </param>
    /// <returns>The command. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="command"/> holds the character U+0000 or is longer than a message, or a value in the options is not
    /// allowed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SshCommandOptions.ForwardAgent"/> is another one than that of a session which is open on this connection.
    /// </exception>
    /// <exception cref="SshChannelException">
    /// The server refused the terminal, the command or the session, of which OpenSSH allows ten at a time on one connection. One
    /// counts until shortly after it has closed.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The connection has ended. The command may run or have run all the same, whatever
    /// <see cref="RemoteException.IsTransient"/> says, so repeat only one that may run twice.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SshCommand> StartCommandAsync(
        string command,
        SshCommandOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(command);
        SshSessionStart start = SshSessionStart.Command(command, options ?? new SshCommandOptions());
        return new SshCommand(await OpenSessionAsync(start, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Runs a command to its end, without input, and returns its status and what it wrote.</summary>
    /// <remarks>
    /// A status other than 0 is a result and no exception. Of each output the first
    /// <see cref="SshCommandOptions.MaxOutputLength"/> bytes are kept. Both outputs are read at the same time, which a program
    /// that starts the command itself has to do too, as <see cref="SshCommand"/> says.
    /// </remarks>
    /// <param name="command">
    /// The command line. The server hands it to the user's shell, which splits it into words, so what comes from elsewhere has to
    /// be quoted for that shell. It is not logged, but others on the host may see it in the list of processes.
    /// </param>
    /// <param name="options">The variables, the terminal and the limit of the outputs, or null for the defaults.</param>
    /// <param name="cancellationToken">
    /// Cancels the wait and closes the channel. That does not end the command on the host, which may go on:
    /// <see cref="StartCommandAsync"/> and <see cref="SshCommand.SendSignalAsync"/> can end it.
    /// </param>
    /// <returns>The result, once the server has closed the channel of the command.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="command"/> holds the character U+0000 or is longer than a message, or a value in the options is not
    /// allowed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SshCommandOptions.ForwardAgent"/> is another one than that of a session which is open on this connection.
    /// </exception>
    /// <exception cref="SshChannelException">
    /// The server refused the terminal, the command or the session, of which OpenSSH allows ten at a time on one connection. One
    /// counts until shortly after it has closed.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The connection ended before the command did. The command may have run or may still run, whatever
    /// <see cref="RemoteException.IsTransient"/> says, so repeat only one that may run twice.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SshCommandResult> RunCommandAsync(
        string command,
        SshCommandOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(command);
        SshSessionStart start = SshSessionStart.Command(command, options ?? new SshCommandOptions());
        var running = new SshCommand(await OpenSessionAsync(start, cancellationToken).ConfigureAwait(false));
        await using (running.ConfigureAwait(false))
        {
            return await running.FinishAsync(start.MaxOutputLength, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Starts a subsystem, a program that the server knows by name.</summary>
    /// <param name="name">The name, such as <c>sftp</c>.</param>
    /// <param name="cancellationToken">Cancels the call, which then closes what it had opened.</param>
    /// <returns>The subsystem. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or holds the character U+0000.</exception>
    /// <exception cref="SshChannelException">
    /// The server does not have the subsystem or refused the session, of which OpenSSH allows ten at a time on one connection.
    /// One counts until shortly after it has closed.
    /// </exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SshSubsystem> OpenSubsystemAsync(string name, CancellationToken cancellationToken = default) =>
        StartSubsystemAsync(name, sink: null, cancellationToken);

    /// <summary>
    /// Has the server connect to a host as it sees it, and returns a stream that leads there, as <c>ssh -W</c> does. The way from
    /// here to the server is encrypted, the way from the server to the target is not.
    /// </summary>
    /// <remarks>
    /// Disposing the stream is the only way to end this side of it, and it ends the other side too. A protocol in which one side
    /// closes its half and reads on cannot be spoken through it.
    /// </remarks>
    /// <param name="target">The host and port the server connects to. The server looks the name up.</param>
    /// <param name="cancellationToken">Cancels the call. It has no effect on a stream that was returned.</param>
    /// <returns>
    /// The stream. It is asynchronous only, and one read and any number of writes may be under way at the same time. Its failures
    /// are <see cref="RemoteException"/>s. The caller disposes it, which closes the connection to the target.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="SshChannelException">
    /// The server does not allow it, or could not connect. <see cref="SshChannelException.Reason"/> says which.
    /// </exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<Stream> OpenTcpAsync(RemoteEndpoint target, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(target);
        SshChannel channel = await _channels
            .OpenAsync(
                "direct-tcpip",
                $"a tunnel to {RemoteText.EscapeShort(target.ToString())}",
                TargetOf(target),
                SshErrorOutput.Discard,
                sink: null,
                cancellationToken
            )
            .ConfigureAwait(false);
        return new SshChannelStream(channel, SshStreamKind.Tunnel);
    }

    /// <summary>
    /// Ends the connection and everything on it. It says goodbye to the server, waits at most two seconds for the way out to be
    /// clear, and never throws. Every call waits for the same end. Later calls of the other methods throw
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A task that completes when the connection has ended and the ports of its forwards are free.</returns>
    public async ValueTask DisposeAsync()
    {
        _isDisposed = true;
        await _transport.DisposeAsync().ConfigureAwait(false);
        await _closed.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// Adds a forward, which passes connections on between a port or a socket here and one on the server's side. It is stopped
    /// until <see cref="SshForward.StartAsync"/> is called.
    /// </summary>
    /// <param name="request">What listens where, and where its connections lead.</param>
    /// <returns>
    /// The forward. Disposing it stops it and takes it off <see cref="Forwards"/>; disposing the connection stops it too.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    public SshForward AddForward(SshForwardRequest request)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(request);
        return _forwards.Add(request);
    }

    // The output goes to the sink, on the connection's receiving loop, and the subsystem's stream only writes.
    internal Task<SshSubsystem> OpenSubsystemAsync(string name, IRemoteByteSink output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        return StartSubsystemAsync(name, output, cancellationToken);
    }

    // Reaches the host and agrees on keys with it, all within the connect's one deadline. The stream is the transport's from the
    // moment that one is asked, whatever becomes of it.
    private static async Task<SshTransport> ConnectTransportAsync(
        SshConnectionOptions settings,
        RemoteEndpoint endpoint,
        CancellationToken cancellationToken
    )
    {
        var options = new SshTransportOptions
        {
            Endpoint = endpoint,
            HostKeyVerifier = settings.HostKeyVerifier,
            Algorithms = settings.Algorithms,
            Limits = settings.Limits,
            RekeyAfterBytes = settings.RekeyAfterBytes,
            RekeyAfter = settings.RekeyAfter,
            RekeyTimeout = settings.RekeyTimeout,
            KeepAliveInterval = settings.KeepAliveInterval,
            KeepAliveMaxUnanswered = settings.KeepAliveMaxUnanswered,
            Logger = settings.Logger,
            Progress = settings.Progress,
            Time = settings.Time,
        };

        // Until the route has said what it is doing, a timeout can name no more than this phase and the host itself.
        using var deadline = new RemoteDeadline(
            settings.ConnectTimeout,
            RemotePhase.Connecting,
            endpoint,
            settings.Time,
            cancellationToken
        );
        var request = new ConnectionRequest(endpoint)
        {
            Limits = settings.Limits,
            Logger = settings.Logger,
            Progress = settings.Progress,
            Time = settings.Time,
        };
        Stream stream = await ConnectionRouteOpener.OpenAsync(settings.Route, request, deadline).ConfigureAwait(false);
        return await SshTransport.ConnectAsync(stream, options, deadline).ConfigureAwait(false);
    }

    // string host, uint32 port, and the address and port the connection came from (RFC 4254 section 7.2). This side listens
    // nowhere, so the last two say what `ssh -W` says. An endpoint's host has no brackets, which the
    // system of the server would not read.
    private static byte[] TargetOf(RemoteEndpoint target)
    {
        using var body = new WireBuffer();
        body.WriteText(target.Host);
        body.WriteUInt32((uint)target.Port);
        body.WriteText("127.0.0.1");
        body.WriteUInt32(65_535);
        return body.Span.ToArray();
    }

    private async Task<SshSubsystem> StartSubsystemAsync(string name, IRemoteByteSink? sink, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(name);
        SshSessionStart start = SshSessionStart.Subsystem(name, sink);
        return new SshSubsystem(await OpenSessionAsync(start, cancellationToken).ConfigureAwait(false));
    }

    // The server may ask for a session's agent before the session is open, so the forwarder hears of it first.
    private Task<SshChannel> OpenSessionAsync(SshSessionStart start, CancellationToken cancellationToken) =>
        start.Agent is { } connector
            ? _agents.OpenAsync(connector, () => SshSession.OpenAsync(_transport, _channels, start, cancellationToken))
            : SshSession.OpenAsync(_transport, _channels, start, cancellationToken);

    // Runs beside the connection to its end, and then ends Closed as the link has ended.
    private async Task FollowAsync(bool ownsForwards)
    {
        await _transport.Closed.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Exception? cause = _transport.Closed.Exception?.InnerException;
        try
        {
            RemoteException end =
                cause as RemoteException
                ?? new RemoteConnectionException("This side has closed the connection.", isTransient: false, Endpoint);
            _forwards.Detach(end);
            if (ownsForwards)
            {
                _forwards.End(end);
            }
        }
        finally
        {
            WasDisposed = _isDisposed;
            if (cause is null)
            {
                _closed.SetResult();
            }
            else
            {
                _closed.SetException(cause);

                // Perhaps nobody waits for it, and then it is no unobserved exception.
                _ = _closed.Task.Exception;
            }
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_isDisposed, this);
}
