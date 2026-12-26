using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// A connection to an SSH server that is made again when it is lost. Its forwards move over to the next connection. What was
/// opened on the lost one, such as a shell, does not.
/// </summary>
/// <remarks>
/// <para>
/// What the options hold is used again at every attempt: the keys, the secrets, the agent connectors, the route and the verifier
/// of the host keys. So it may be disposed only once <see cref="Closed"/> has ended. The <c>using</c> of a key stands in front of
/// the <c>await using</c> of this object, whose block ends first, and not around the connect alone, which would do for an
/// <see cref="SshConnection"/>. An attempt that finds a key disposed fails with the <see cref="ObjectDisposedException"/>, and
/// that is the end. The callbacks and the progress are called again at every attempt too, whether somebody is there to answer or
/// not.
/// </para>
/// <para>
/// It connects again after a failure that time may mend, which is a <see cref="RemoteException"/> whose
/// <see cref="RemoteException.IsTransient"/> is true: the network is gone, the host or the way to it is away, a time limit has
/// run out, the server goes down for a restart. <see cref="SshReconnectPolicy"/> says how long it waits and how often it tries.
/// Any other failure stops it at once, and <see cref="Closed"/> has it: a host key that is not accepted, a login that the server
/// or a proxy refuses, a breach of the protocol, whatever a callback of the application throws. The next attempt would only meet
/// it again, and a wrong password that is sent once a minute locks the account. A jump host on the way is given to
/// <see cref="SshJumpRoute"/> by its options. A route over an open <see cref="SshConnection"/> cannot make that connection again:
/// once it is lost, the next attempt fails for good and this object stops.
/// </para>
/// <para>
/// Shells, commands, subsystems and what is built on them stay with the connection they were opened on and fail with it. The
/// application opens them anew on the connection that <see cref="WaitForConnectionAsync"/> gives it. The connections belong to
/// this object, which also closes them. An application that disposes <see cref="Current"/> ends this object with it, also when
/// that connection is just being lost. Once <see cref="SshConnection.Closed"/> of a lost connection has ended, disposing that
/// one changes nothing.
/// </para>
/// <para>Every member may be called from any thread, beside others.</para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshReconnectingConnection : IAsyncDisposable
{
    private readonly SshConnectionOptions _options;
    private readonly SshReconnectPolicy _policy;
    private readonly ForwardSet _forwards;
    private readonly RemoteEndpoint _endpoint;

    // Cancelled when this object is disposed, and never disposed itself: it has neither a timer nor a link, and what an attempt
    // has left behind may still use its token.
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards what follows, for a few instructions and never during a call of a handler, the logger, the forwards or a connection.
    private readonly Lock _gate = new();
    private SshReconnectState _state = SshReconnectState.Connected;
    private SshConnection? _current;

    // Ends with the connection after the current one, or with the reason why there will be none.
    private TaskCompletionSource<SshConnection> _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // What the handlers have yet to hear, and whether somebody is telling them.
    private readonly Queue<SshReconnectEventArgs> _untold = new();
    private bool _isTelling;

    private SshReconnectingConnection(
        SshConnectionOptions options,
        SshReconnectPolicy policy,
        ForwardSet forwards,
        SshConnection first
    )
    {
        _options = options;
        _policy = policy;
        _forwards = forwards;
        _endpoint = first.Endpoint;
        _current = first;
    }

    /// <summary>
    /// What it is doing. It leaves <see cref="SshReconnectState.Connected"/> once the lost connection has closed, which is a
    /// moment after <see cref="Current"/> has become null.
    /// </summary>
    public SshReconnectState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>
    /// Raised for each change of <see cref="State"/>, in order. The first connection raises none, for it is there before anybody
    /// can listen. What happened before a handler was added is not told again: read <see cref="State"/> after adding it.
    /// </summary>
    /// <remarks>
    /// The handlers run on the thread pool, for one event at a time, so an application with a user interface moves to its own
    /// thread. One that takes long holds up the events after it and nothing else, and one that throws is logged. A handler may
    /// dispose this object.
    /// </remarks>
    public event EventHandler<SshReconnectEventArgs>? StateChanged;

    /// <summary>
    /// The connection, or null while there is none: from the moment one is lost until the next one is logged in, and for good
    /// once this object has stopped or is disposed. It belongs to this object, and disposing it stops this object in order.
    /// </summary>
    public SshConnection? Current
    {
        get
        {
            lock (_gate)
            {
                return Alive;
            }
        }
    }

    /// <summary>
    /// Completes when the application has ended the connection, by disposing this object or <see cref="Current"/>. When it
    /// stopped for any other reason, the task faults with the failure that was the reason. From then on nothing that the options
    /// hold is used, and the forwards listen no more. An application that does not wait for it need not look at it.
    /// </summary>
    public Task Closed => _closed.Task;

    /// <summary>
    /// The forwards that <see cref="AddForward"/> has added, without those that have been disposed since. They are the same as
    /// those of <see cref="Current"/>.
    /// </summary>
    public IReadOnlyList<SshForward> Forwards => _forwards.Snapshot();

    // Under the lock. One that has ended serves nobody any more, although it takes a moment until it has closed.
    private SshConnection? Alive =>
        _current is { HasEnded: false } current && !_stopping.IsCancellationRequested ? current : null;

    /// <summary>
    /// Connects to a host, checks its key and logs the user in, as an <see cref="SshConnection"/> does, and keeps that up from
    /// then on.
    /// </summary>
    /// <remarks>
    /// This first connect is not repeated. It fails as that of an <see cref="SshConnection"/> does, so a name that is misspelt
    /// or a password that is wrong shows at once.
    /// </remarks>
    /// <param name="options">
    /// Where to connect to, as whom, and how. They are copied, and every later attempt goes by the same copy. The keys, secrets
    /// and other objects in them are not copied, and have to be there until <see cref="Closed"/> has ended.
    /// </param>
    /// <param name="policy">When to connect again, or null for the defaults.</param>
    /// <param name="cancellationToken">
    /// Cancels this first connect. It has no effect on what this method has returned.
    /// </param>
    /// <returns>The connection. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A value in the options is not allowed, and the message starts with its name; or the user name, a password or an answer is
    /// too long for a message, which holds 32,768 bytes. The options of the jump hosts on the way count too, and the message then
    /// starts with <c>Route</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The options, or those of a jump host, have no <see cref="SshConnectionOptions.HostKeyVerifier"/>; or a callback gave
    /// another number of answers than the server asked for.
    /// </exception>
    /// <exception cref="RemoteConnectionException">
    /// The host, a proxy or a jump host could not be reached, or the connection was lost, in the login too when the server had
    /// refused nothing by then and no password or typed answer was waiting for its verdict. <see cref="RemoteConnectionException.Phase"/> says when that was.
    /// </exception>
    /// <exception cref="RemoteTimeoutException">
    /// <see cref="SshConnectionOptions.ConnectTimeout"/> or <see cref="SshConnectionOptions.AuthenticationTimeout"/> ran out. When
    /// the server had refused a way to log in before the second of them ran out, it is an
    /// <see cref="SshAuthenticationException"/> instead.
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
    public static async Task<SshReconnectingConnection> ConnectAsync(
        SshConnectionOptions options,
        SshReconnectPolicy? policy = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        SshConnectionOptions settings = options.Copy();
        SshReconnectPolicy plan = policy ?? new SshReconnectPolicy();
        var forwards = new ForwardSet(settings.Logger, settings.Time, plan.DelayOf);
        SshConnection first = await SshConnection.ConnectAsync(settings, forwards, cancellationToken).ConfigureAwait(false);
        long since = settings.Time.GetTimestamp();
        var connection = new SshReconnectingConnection(settings, plan, forwards, first);

        // On the pool and without the caller's execution context, whose values would live as long as this object does.
        ThreadPool.UnsafeQueueUserWorkItem(
            static state => _ = state.Connection.RunAsync(state.First, state.Since),
            (Connection: connection, First: first, Since: since),
            preferLocal: false
        );
        return connection;
    }

    /// <summary>
    /// Returns the connection, or the next one while there is none. An application that has lost its shell waits here and opens
    /// another one.
    /// </summary>
    /// <param name="cancellationToken">
    /// Cancels the wait and nothing else. Without it the wait lasts as long as connecting again is tried.
    /// </param>
    /// <returns>
    /// The connection, which may be lost at any time as well. It belongs to this object, and disposing it stops this object in
    /// order.
    /// </returns>
    /// <exception cref="RemoteException">
    /// A failure has stopped this object: it is thrown here. An exception of any other type is one that a callback or another
    /// object in the options has thrown.
    /// </exception>
    /// <exception cref="ObjectDisposedException">This object or its connection was disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SshConnection> WaitForConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<SshConnection>(cancellationToken);
        }

        Task<SshConnection> next;
        lock (_gate)
        {
            if (Alive is { } current)
            {
                return Task.FromResult(current);
            }

            next = _next.Task;
        }

        return next.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Adds a forward, which is stopped until <see cref="SshForward.StartAsync"/> starts it. It belongs to this object and not to
    /// one of its connections: when the connection is lost and made again, a forward that was started and not stopped starts
    /// again, with its counts and its handlers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A start while there is no connection waits for the next one. A forward that asked for port 0 asks for the port it had, and
    /// for a new one only when it does not get that.
    /// </para>
    /// <para>
    /// A server keeps the port of a lost connection until it has noticed the loss, which may take minutes. So a forward that
    /// fails to start again is tried again after the delays of the <see cref="SshReconnectPolicy"/>, for as long as there is a
    /// connection. The exception is a Unix domain socket on the server, which is asked for once, because the file of the old one
    /// stays until somebody deletes it.
    /// </para>
    /// </remarks>
    /// <param name="request">What listens where, and what it leads to.</param>
    /// <returns>The forward. Disposing it stops it and takes it off <see cref="Forwards"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">This object is disposed.</exception>
    public SshForward AddForward(SshForwardRequest request)
    {
        ObjectDisposedException.ThrowIf(_stopping.IsCancellationRequested, this);
        ArgumentNullException.ThrowIfNull(request);
        return _forwards.Add(request);
    }

    /// <summary>
    /// Ends the connection and everything on it, or gives up the attempt that is under way, and connects no more. It never
    /// throws, and every call waits for the same end. Once it has returned, what the options hold may be disposed.
    /// </summary>
    /// <returns>A task that completes when <see cref="Closed"/> has ended.</returns>
    public async ValueTask DisposeAsync()
    {
        _ = StopAsync();
        await _closed.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    // CancelAsync, because Cancel would run right here what the application's route has registered on its token. Nobody waits for
    // that either, for it may block or throw.
    private async Task StopAsync() => await _stopping.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    // The one flow that changes the state, from the first connection to the end.
    private async Task RunAsync(SshConnection first, long since)
    {
        Exception? failure;
        try
        {
            failure = await KeepConnectedAsync(first, since).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Nothing is known to get here. If it does, nobody may be left to wait for ever.
            failure = e;
        }

        Exception cause =
            failure
            ?? new ObjectDisposedException(
                typeof(SshReconnectingConnection).FullName,
                "The connection was ended by this side and is not made again."
            );
        _forwards.End(cause);
        Enter(new SshReconnectEventArgs(SshReconnectState.Stopped, 0, TimeSpan.Zero, failure));

        // Perhaps nobody waits for the two, and then their exceptions are no unobserved ones.
        _next.SetException(cause);
        _ = _next.Task.Exception;
        if (failure is null)
        {
            _closed.SetResult();
        }
        else
        {
            _closed.SetException(failure);
            _ = _closed.Task.Exception;
        }
    }

    // Returns once there will be no other connection: the failure that is the reason, or null when the application wanted it so.
    private async Task<Exception?> KeepConnectedAsync(SshConnection first, long since)
    {
        SshConnection? connection = first;
        Exception? failure = null;
        int attempt = 0;
        while (true)
        {
            if (connection is not null)
            {
                failure = await WaitForEndAsync(connection).ConfigureAwait(false);
                if (_options.Time.GetElapsedTime(since) >= _policy.LongestDelay)
                {
                    attempt = 0;
                }
            }

            if (failure is not RemoteException { IsTransient: true } || attempt >= _policy.MaxAttempts)
            {
                return failure;
            }

            // The count stays at the last number rather than to pass it. Only a policy of milliseconds ever gets there.
            attempt = Math.Min(attempt, int.MaxValue - 1) + 1;
            (connection, failure) = await TryAgainAsync(attempt, failure).ConfigureAwait(false);
            since = _options.Time.GetTimestamp();
            if (connection is not null && !_stopping.IsCancellationRequested)
            {
                Enter(new SshReconnectEventArgs(SshReconnectState.Connected, attempt, TimeSpan.Zero, null), connection);
            }
        }
    }

    // How a connection has ended, or null when it was the application that ended it. When this object is disposed, this is what
    // ends its connection.
    private async Task<Exception?> WaitForEndAsync(SshConnection connection)
    {
        await connection.Closed.WaitAsync(_stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_stopping.IsCancellationRequested)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            return null;
        }

        // The link may have broken a moment before the application disposed the connection, or while it did.
        return connection.WasDisposed ? null : connection.Closed.Exception?.InnerException;
    }

    // One attempt: the wait, and the connect. It gives a connection or a failure, or neither when this object is disposed.
    private async Task<(SshConnection? Connection, Exception? Failure)> TryAgainAsync(int attempt, Exception failure)
    {
        // The timer runs before anybody hears of the wait, so what is announced is over when its time is.
        TimeSpan delay = _policy.DelayOf(attempt);
        Task wait = Task.Delay(delay, _options.Time, _stopping.Token);
        Enter(new SshReconnectEventArgs(SshReconnectState.Waiting, attempt, delay, failure));
        await wait.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_stopping.IsCancellationRequested)
        {
            return (null, null);
        }

        Enter(new SshReconnectEventArgs(SshReconnectState.Connecting, attempt, TimeSpan.Zero, failure));
        try
        {
            return (await SshConnection.ConnectAsync(_options, _forwards, _stopping.Token).ConfigureAwait(false), null);
        }
        catch (Exception e)
        {
            return (null, _stopping.IsCancellationRequested ? null : e);
        }
    }

    // Every change of the state. A connection comes with the state Connected and goes with the next one.
    private void Enter(SshReconnectEventArgs change, SshConnection? connection = null)
    {
        SshReconnectLog.Entering(_options.Logger, _endpoint, change);
        TaskCompletionSource<SshConnection>? waited = null;
        bool isTelling;
        lock (_gate)
        {
            _state = change.State;
            _current = connection;
            if (connection is not null)
            {
                waited = _next;
                _next = new TaskCompletionSource<SshConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _untold.Enqueue(change);
            isTelling = _isTelling;
            _isTelling = true;
        }

        waited?.SetResult(connection!);
        if (!isTelling)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static self => self.TellHandlers(), this, preferLocal: false);
        }
    }

    // On the pool, and never twice at the same time, which keeps the events in order.
    private void TellHandlers()
    {
        while (true)
        {
            SshReconnectEventArgs? change;
            lock (_gate)
            {
                if (!_untold.TryDequeue(out change))
                {
                    _isTelling = false;
                    return;
                }
            }

            foreach (EventHandler<SshReconnectEventArgs> handler in Delegate.EnumerateInvocationList(StateChanged))
            {
                try
                {
                    handler(this, change);
                }
                catch (Exception e)
                {
                    string message = $"A handler of {nameof(StateChanged)} for the connection to {_endpoint} has thrown.";
                    RemoteDiagnostics.Log(_options.Logger, LogLevel.Warning, message, e);
                }
            }
        }
    }
}
