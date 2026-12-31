using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>
/// Passes connections on, inside the SSH connection, from an address on one side to a target that the other side reaches:
/// <see cref="SshForwardRequest"/> says which side listens. It is made by <c>AddForward</c> of a connection, and does nothing
/// until <see cref="StartAsync"/> is called.
/// </summary>
/// <remarks>
/// <para>
/// Whoever reaches the address the forward listens on uses it without any login (see <see cref="SshForwardRequest"/>). The
/// forward takes as many connections at a time as <see cref="RemoteLimits.MaxChannels"/> says; those beyond wait on this
/// machine, and are refused on the server.
/// </para>
/// <para>
/// Each connection ends with its two ends, with the forward or with the SSH connection, whichever comes first. A program whose TCP
/// connection is cut short gets a reset and not an orderly end, so that it never takes a part of the data for all of it. A Unix
/// socket has no reset.
/// </para>
/// <para>
/// Its members may be used from any thread. The events are raised on the thread pool, one at a time and in the order in which
/// things happened; a handler that throws is logged and changes nothing. When a handler runs, the forward may be in another state
/// already. <see cref="StopAsync(CancellationToken)"/> and <see cref="DisposeAsync"/> do not wait for the handlers: the last
/// events, <see cref="SshForwardState.Stopped"/> among them, may still be raised after they have returned. Take a handler off
/// first when it must not be called any more.
/// </para>
/// </remarks>
public sealed class SshForward : IAsyncDisposable
{
    private readonly ForwardSet _set;

    // The lock of the set, which guards all that follows but the two counts.
    private readonly Lock _gate;
    private readonly List<SshForwardConnection> _connections = [];

    private SshForwardState _state;
    private SshForwardAddress? _boundTo;
    private RemoteException? _failure;

    // Those who wait for a start, or null when nobody does.
    private PendingStart? _start;

    // The one that listens or is about to, and all that have not ended yet, that one included.
    private ForwardRun? _run;
    private readonly List<ForwardRun> _runs = [];

    // The stop under way. A start waits for it.
    private Task? _stopping;

    // It has listened and was not stopped since, so it listens again by itself where the set makes connections again.
    private bool _isKept;

    // Whether the run that is about to listen is one that the forward has begun by itself, or would have before long.
    private bool _isOwnTry;

    // The time has come for that, and the timer that says so after a try that failed.
    private bool _isDue;
    private ITimer? _retry;
    private int _failedTries;

    // The port it had last, which a request for any port asks for again.
    private int _lastPort;
    private bool _isDisposed;

    // What the handlers have not heard yet, in order, and whether somebody is telling them.
    private readonly Queue<EventArgs> _untold = new();
    private bool _isTelling;

    private SemaphoreSlim? _places;
    private long _bytesSent;
    private long _bytesReceived;

    internal SshForward(ForwardSet set, SshForwardRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _set = set;
        _gate = set.Gate;
        Request = request;
    }

    /// <summary>What the forward does.</summary>
    public SshForwardRequest Request { get; }

    /// <summary>Whether the forward listens at this moment.</summary>
    public SshForwardState State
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
    /// Why <see cref="State"/> is <see cref="SshForwardState.Failed"/>: the server or this machine did not let the forward listen,
    /// or the SSH connection has ended. Null in every other state.
    /// </summary>
    public RemoteException? Failure
    {
        get
        {
            lock (_gate)
            {
                return _state == SshForwardState.Failed ? _failure : null;
            }
        }
    }

    /// <summary>
    /// Where the forward listens: what was asked for, with the port that is in use. Null unless <see cref="State"/> is
    /// <see cref="SshForwardState.Listening"/>.
    /// </summary>
    public SshForwardAddress? BoundTo
    {
        get
        {
            lock (_gate)
            {
                return _boundTo;
            }
        }
    }

    /// <summary>The connections that go through the forward at this moment, in the order in which they came.</summary>
    public IReadOnlyList<SshForwardConnection> Connections
    {
        get
        {
            lock (_gate)
            {
                return [.. _connections];
            }
        }
    }

    /// <summary>
    /// The bytes that went to the server through all connections since the forward was added, including those that have ended.
    /// </summary>
    public long BytesSent => Interlocked.Read(ref _bytesSent);

    /// <summary>
    /// The bytes that came from the server through all connections since the forward was added, including those that have ended.
    /// </summary>
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);

    // The places of the connections, taken by each one until it has ended and the application has heard why. There since the
    // first start.
    internal SemaphoreSlim Places => _places!;

    internal ISimpleLogger? Logger => _set.Logger;

    // What listens and what has not ended yet. For tests alone: one says that a listener is broken, which no system does on
    // demand, and others wait for the end.
    internal IReadOnlyList<ForwardRun> RunsForTests
    {
        get
        {
            lock (_gate)
            {
                return [.. _runs];
            }
        }
    }

    /// <summary>
    /// Raised for each state that the forward enters. When its connection is made again after a loss, this is how to learn that it
    /// listens again, and on which port.
    /// </summary>
    /// <remarks>
    /// This is also how to learn that the forward itself has come to an end, or that a start has failed: the state is
    /// <see cref="SshForwardState.Failed"/> then, and <see cref="SshForwardStateEventArgs.Failure"/> says why. A forward that has
    /// failed raises it again when it fails for another reason, such as a server that refuses the port after a reconnect. A try
    /// that fails as the one before it did is not told.
    /// </remarks>
    public event EventHandler<SshForwardStateEventArgs>? StateChanged;

    /// <summary>
    /// Raised when one connection could not be passed on. The forward goes on: its own end is told by <see cref="StateChanged"/>.
    /// </summary>
    /// <remarks>
    /// It is not raised for a connection that breaks after it was passed on, because its two ends notice that, nor for one that
    /// is cut because the forward or the SSH connection has ended.
    /// </remarks>
    public event EventHandler<SshForwardConnectionFailedEventArgs>? ConnectionFailed;

    /// <summary>
    /// Starts to listen. It returns when the forward listens, at once when it already does, and joins a start that is under way.
    /// While a stop is under way it waits for that first.
    /// </summary>
    /// <remarks>
    /// After a failure it may be called again. On a connection that is made again after a loss it waits for the next one while
    /// there is none.
    /// </remarks>
    /// <param name="cancellationToken">
    /// Ends the wait of this call. The start itself is given up when nobody waits for it any more, and the forward is stopped
    /// then. One that listens again by itself after a reconnect goes on with that, as if nobody had asked.
    /// </param>
    /// <returns>A task that completes when the forward listens.</returns>
    /// <exception cref="SshForwardException">
    /// This machine cannot listen on the address, or the server refuses to.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The connection has ended and is not made again. That an <see cref="SshConnection"/> was disposed is such an end too.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// The forward or its <see cref="SshReconnectingConnection"/> is disposed.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled, or the forward was stopped while it was starting.
    /// </exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task outcome;
        PendingStart? start = null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (_state == SshForwardState.Listening)
            {
                return;
            }

            if (_set.Ended is { } end)
            {
                Enter(SshForwardState.Failed, failure: end.Failure);
                outcome = end.Starts;
            }
            else
            {
                start = _start ??= new PendingStart();
                start.Waiting++;
                outcome = start.Outcome.Task;
                Advance();
            }
        }

        if (start is not null)
        {
            await outcome.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (HasLeft(start))
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }

        await outcome.ConfigureAwait(false);
    }

    /// <summary>
    /// Stops listening, cuts the connections that go through the forward and waits for their end. A forward that is stopped does
    /// nothing until it is started again.
    /// </summary>
    /// <remarks>
    /// Where the forward listens on the server, that is asked to stop. A server that refuses, or does not answer within ten
    /// seconds, may go on listening, which is logged as a warning. What still comes from there is refused.
    /// </remarks>
    /// <param name="cancellationToken">Ends the wait of this call. The forward stops all the same.</param>
    /// <returns>A task that completes when nothing goes through the forward any more.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled before the forward had stopped.</exception>
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Stop().WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Stops the forward and takes it off the list of its connection. It cannot be started again. It never throws, and may be
    /// called again.
    /// </summary>
    /// <returns>A task that completes when nothing goes through the forward any more.</returns>
    public async ValueTask DisposeAsync()
    {
        Task stopping;
        lock (_gate)
        {
            _isDisposed = true;
            stopping = Stop();
        }

        await stopping.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _set.Remove(this);
    }

    // Whether a try that fails is followed by another one. A server gives a port free once it notices that the last connection is
    // gone, but the file of a socket stays.
    private bool IsTriedAgain =>
        _isKept && _set.RetryDelay is not null && Request is not { Kind: SshForwardKind.Remote, Listen.Path: not null };

    // The rest is for the parts of the forward. The next three are called by the set, under the lock.

    internal void OnAttached()
    {
        _isDue = _isKept;
        _failedTries = 0;
        Advance();
    }

    // Adds all that has not ended to `runs`, for the set to abort. True when the application is told that
    // the forward has failed.
    internal bool OnDetached(RemoteException cause, List<ForwardRun> runs)
    {
        StopRetrying();
        _isDue = false;
        runs.AddRange(_runs);
        if (_run is { } run)
        {
            _run = null;
            run.Close();
            _ = EndAsync(run);
        }

        bool isTold = _isKept && _start is null && Enter(SshForwardState.Failed, failure: cause);

        // Whoever waits for a start goes on waiting, for the next connection or the end.
        Advance();
        return isTold;
    }

    internal void OnEnded(ForwardEnd end)
    {
        if (_start is { } start)
        {
            _start = null;
            Enter(SshForwardState.Failed, failure: end.Failure);
            start.Outcome.TrySetFromTask(end.Starts);
        }
        else if (_isKept)
        {
            // It was told of the loss, and waited for a connection that does not come any more.
            Enter(SshForwardState.Failed, failure: end.Failure);
        }
    }

    // The run cannot listen, or what it listened with is broken. Nothing happens when it is not the one that counts any more.
    internal void OnFailed(ForwardRun run, SshForwardException failure)
    {
        bool isTold;
        lock (_gate)
        {
            if (_run != run)
            {
                return;
            }

            _run = null;
            run.Close();
            _ = EndAsync(run);
            isTold = Enter(SshForwardState.Failed, failure: failure);
            if (_start is { } start)
            {
                _start = null;
                start.Outcome.TrySetException(failure);
            }

            if (IsTriedAgain && _set.RetryDelay is { } delay)
            {
                _retry = _set.Time.CreateTimer(
                    static state => ((SshForward)state!).OnRetryDue(),
                    this,
                    delay(++_failedTries),
                    Timeout.InfiniteTimeSpan
                );
            }
        }

        ForwardLog.Failed(this, failure, isKnown: !isTold);
    }

    // A connection has come, with a place that was taken for it.
    internal void Add(SshForwardConnection connection)
    {
        lock (_gate)
        {
            _connections.Add(connection);
        }
    }

    // It has ended. One with a failure keeps its place until the handlers have heard of it, so that a server which opens what
    // cannot be passed on does not pile up events in front of a slow handler.
    internal void Remove(SshForwardConnection connection, RemoteException? failure)
    {
        lock (_gate)
        {
            _connections.Remove(connection);
            if (failure is not null)
            {
                Tell(new SshForwardConnectionFailedEventArgs(connection, failure));
                return;
            }
        }

        Places.Release();
    }

    internal void CountSent(int bytes) => Interlocked.Add(ref _bytesSent, bytes);

    internal void CountReceived(int bytes) => Interlocked.Add(ref _bytesReceived, bytes);

    // The wait of one call of StartAsync is over. True when the start is still under way, which means that the token has ended
    // the wait: the call has left then, and the last one takes the start with it, unless the forward tries by itself too.
    private bool HasLeft(PendingStart start)
    {
        lock (_gate)
        {
            if (_start != start)
            {
                return false;
            }

            start.Waiting--;
            if (start.Waiting == 0)
            {
                _start = null;
                if (_isKept && (_run is null || _isOwnTry))
                {
                    // It goes on trying, now or on the next connection, as if nobody had asked.
                    Enter(SshForwardState.Failed, failure: _failure);
                }
                else
                {
                    _ = Stop();
                }
            }

            return true;
        }
    }

    private void OnRetryDue()
    {
        lock (_gate)
        {
            if (_retry is null)
            {
                return;
            }

            StopRetrying();
            _isDue = true;
            Advance();
        }
    }

    private async Task OpenAsync(ForwardRun run)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        SshForwardAddress boundTo;
        try
        {
            boundTo = await run.OpenAsync().ConfigureAwait(false);
        }
        catch (SshForwardException e)
        {
            OnFailed(run, e);
            return;
        }
        catch (RemoteException)
        {
            // The connection has ended. The set is about to hear of it, and what to do next depends on what it hears.
            return;
        }
        catch (Exception e)
        {
            // It was closed, and then nothing happens here. Nothing else is known to get here.
            string message = $"The forward met an unexpected {e.GetType().Name}.";
            OnFailed(run, new SshForwardException(message, SshForwardError.CannotListen, isTransient: false, null, e));
            return;
        }

        lock (_gate)
        {
            if (_run != run)
            {
                return;
            }

            _isKept = true;
            _failedTries = 0;
            _lastPort = boundTo.Port;
            Enter(SshForwardState.Listening, boundTo);
            _start?.Outcome.TrySetResult();
            _start = null;
        }

        ForwardLog.Listens(this, boundTo);
    }

    private async Task EndAsync(ForwardRun run)
    {
        await run.DisposeAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _runs.Remove(run);
        }
    }

    private async Task StopAsync(ForwardRun[] runs, SshForwardAddress? boundTo)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        if (boundTo is not null)
        {
            ForwardLog.Stopped(this, boundTo);
        }

        await Task.WhenAll(runs.Select(EndAsync)).ConfigureAwait(false);
        lock (_gate)
        {
            _stopping = null;
            Advance();
        }
    }

    // On the pool, and never twice at the same time, which keeps the events in order.
    private void TellHandlers()
    {
        while (true)
        {
            EventArgs? told;
            lock (_gate)
            {
                if (!_untold.TryDequeue(out told))
                {
                    _isTelling = false;
                    return;
                }
            }

            if (told is SshForwardStateEventArgs change)
            {
                Raise(StateChanged, change, nameof(StateChanged));
            }
            else if (told is SshForwardConnectionFailedEventArgs failed)
            {
                Raise(ConnectionFailed, failed, nameof(ConnectionFailed));
                Places.Release();
            }
        }
    }

    private void Raise<TArgs>(EventHandler<TArgs>? handlers, TArgs args, string name)
    {
        foreach (EventHandler<TArgs> handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                handler(this, args);
            }
            catch (Exception e)
            {
                ForwardLog.HandlerFailed(this, name, e);
            }
        }
    }

    // Everything from here on is called under the lock.

    // Begins to listen when that is wanted, by a caller or by the forward itself, and nothing is in the way.
    private void Advance()
    {
        if (_stopping is not null)
        {
            return;
        }

        if (_start is not null)
        {
            Enter(SshForwardState.Starting, failure: _failure);
        }
        else if (!_isDue)
        {
            return;
        }

        if (_run is not null || _set.Connection is not { } connection)
        {
            return;
        }

        StopRetrying();
        _isOwnTry = _isDue || IsTriedAgain;
        _isDue = false;
        _places ??= new SemaphoreSlim(connection.Channels.Limits.MaxChannels);
        _run =
            Request.Kind == SshForwardKind.Remote
                ? new RemoteForwardRun(this, connection, _lastPort)
                : new LocalForwardRun(this, connection.Channels, _lastPort);
        _runs.Add(_run);
        _ = OpenAsync(_run);
    }

    // Nothing listens any more when it returns. The task ends with the last connection, and never fails.
    private Task Stop()
    {
        StopRetrying();
        _isDue = false;
        _isKept = false;
        _lastPort = 0;
        if (_start is { } start)
        {
            _start = null;
            start.Outcome.TrySetCanceled();
        }

        SshForwardAddress? boundTo = _boundTo;
        foreach (ForwardRun run in _runs)
        {
            run.Close();
        }

        _run = null;
        Enter(SshForwardState.Stopped);
        if (_stopping is null && _runs.Count > 0)
        {
            _stopping = StopAsync([.. _runs], boundTo);
        }

        return _stopping ?? Task.CompletedTask;
    }

    private void StopRetrying()
    {
        _retry?.Dispose();
        _retry = null;
    }

    // True when it is news, which the handlers are told: another state, or another reason for the same failed one.
    private bool Enter(SshForwardState state, SshForwardAddress? boundTo = null, RemoteException? failure = null)
    {
        bool isNews = _state != state || (state == SshForwardState.Failed && !IsSameReason(_failure, failure));
        _state = state;
        _boundTo = boundTo;
        _failure = failure;
        if (isNews)
        {
            // While it starts, `failure` is that of the last try, which the forward goes back to when the start is given up.
            Tell(new SshForwardStateEventArgs(state, boundTo, state == SshForwardState.Failed ? failure : null));
        }

        return isNews;
    }

    // Each try that fails has an exception of its own. What a person reads tells one reason from another.
    private static bool IsSameReason(RemoteException? one, RemoteException? other) =>
        one?.GetType() == other?.GetType() && one?.Message == other?.Message;

    private void Tell(EventArgs told)
    {
        _untold.Enqueue(told);
        if (!_isTelling)
        {
            _isTelling = true;
            ThreadPool.UnsafeQueueUserWorkItem(static self => self.TellHandlers(), this, preferLocal: false);
        }
    }

    // One start, and how many wait for it. It ends as the forward's state says, for all of them.
    private sealed class PendingStart
    {
        public TaskCompletionSource Outcome { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Waiting { get; set; }
    }
}
