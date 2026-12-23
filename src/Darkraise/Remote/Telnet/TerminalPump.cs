using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;

namespace Darkraise.Remote.Telnet;

// Carries a session between its stream and the application, whatever the codec makes of the bytes. What the far end sends is
// decoded and kept until it is read, and what the application writes is encoded and gathered until the stream takes it. The
// stream and the codec are the pump's.
//
// Threads. The receive loop reads the stream. It never waits for the stream to take an answer, and while too much is unread it
// reads no more, so that TCP stops the far end. The send loop writes all that has gathered in one go. WatchAsync is the third
// flow: it alone decides how the session has ended, by what the two loops met, and it closes the stream. The application may call
// from any thread, and nothing that it awaits goes on on a loop, where it could wait for that very loop.
//
// The lock. _gate guards the codec, the bytes that gather, the turns of the writes, and how far the end has come. Nothing is
// completed, logged, called back or awaited under it, and the receive buffer has a lock of its own, which is never taken under
// this one.
//
// An AsyncSignal remembers a Set for which nobody waited, so whoever is woken looks again at what he waited for.
[Experimental("DRREMOTE001")]
internal sealed class TerminalPump : IAsyncDisposable
{
    // What one read of the stream takes at most.
    private const int ReadLength = 16 * 1024;

    // Up to here a write fills the send buffer, and then it waits for room.
    private const int SendLimit = 64 * 1024;

    // How long the receive loop may look for the reason of a write that failed, how long what was accepted may take to leave once
    // the terminal is disposed, and how long the loops and the stream may take to end once the stream is being closed.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    private readonly Stream _stream;
    private readonly ITerminalCodec _codec;
    private readonly TerminalDialer _dialer;
    private readonly Action? _decoded;
    private readonly TerminalReceiveBuffer _received = new();

    // The first wakes the send loop, the second the write that waits for room. Each is set after what it tells of was stored.
    private readonly AsyncSignal _work = new();
    private readonly AsyncSignal _space = new();

    // Completed when DisposeAsync is called, and when nothing is left that it waits for.
    private readonly TaskCompletionSource _disposing = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The two loops. The first brings what it met, or null when the far end sends no more; neither ever faults.
    private Task<RemoteException?> _receiving = Task.FromResult<RemoteException?>(null);
    private Task _sending = Task.CompletedTask;

    // What the send loop writes while the next bytes gather. The two buffers change places under the lock, and in between this
    // one is the send loop's alone.
    private WireBuffer _leaving = new();

    // What follows is guarded by the lock.
    private readonly Lock _gate = new();
    private WireBuffer _filling = new();

    // One write at a time fills the buffer. Those that came after it stand here in the order of the calls, and each is completed
    // when its turn has come. .NET promises no such order for a SemaphoreSlim.
    private readonly LinkedList<TaskCompletionSource> _turns = new();
    private bool _hasWriter;

    // How many of the codec's answers have been written.
    private long _answersWritten;

    // The far end has closed, so nothing more is sent.
    private bool _isSendingOver;

    // What the write that failed threw, and what the application is told of it.
    private Exception? _writeError;
    private RemoteException? _writeFailure;

    // Why nothing can be sent any more, null as long as it can. A write that failed says so first, and once it is decided how the
    // session has ended that counts, but a disposal goes before both.
    private Task? _end;
    private bool _isDisposed;

    // It is decided how the session has ended.
    private bool _isOver;

    // Starts nothing: Start does, and has to follow. `decoded` is called on the receive loop after each read, once the text of
    // that read can be read, and must not throw.
    public TerminalPump(Stream stream, ITerminalCodec codec, TerminalDialer dialer, Action? decoded = null)
    {
        _stream = stream;
        _codec = codec;
        _dialer = dialer;
        _decoded = decoded;
    }

    // Completes when the session has ended in order, always with an empty exit, because neither protocol says how the far end
    // ended. It faults with the failure that every read and everything that sends then throws.
    public Task<TerminalExit> Completion => _completion.Task;

    // Called once. `first` writes what goes out ahead of everything else, and is called before a loop runs.
    public void Start(Action<WireBuffer>? first = null)
    {
        first?.Invoke(_filling);

        // The loops outlive this call, so they do not carry the async locals of its caller along.
        bool flows = !ExecutionContext.IsFlowSuppressed();
        if (flows)
        {
            ExecutionContext.SuppressFlow();
        }

        try
        {
            _receiving = Task.Run(ReceiveAsync);
            _sending = Task.Run(SendAsync);
            _ = Task.Run(WatchAsync);
        }
        finally
        {
            if (flows)
            {
                ExecutionContext.RestoreFlow();
            }
        }
    }

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        _received.ReadAsync(buffer, cancellationToken);

    // Done when every byte is in the send buffer. Writes take turns in the order of the calls. The memory is read until the task
    // has ended, in whatever way, and not afterwards. What a cancelled write has put into the buffer is sent.
    //
    // Not an async method: a write that finds its turn and room free, as that of a key does, allocates nothing.
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        TaskCompletionSource? turn = null;
        int taken = 0;
        lock (_gate)
        {
            if (_end is { } end)
            {
                return new ValueTask(end);
            }

            if (data.IsEmpty)
            {
                return ValueTask.CompletedTask;
            }

            if (_hasWriter)
            {
                turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _turns.AddLast(turn);
            }
            else
            {
                taken = _codec.Encode(data.Span, _filling, SendLimit);
                _hasWriter = taken < data.Length;
            }
        }

        if (taken > 0)
        {
            _work.Set();
        }

        return taken == data.Length ? ValueTask.CompletedTask : WriteRestAsync(data[taken..], turn, cancellationToken);
    }

    // A size or a command, which waits for nobody: it enters the send buffer at once, between two pieces of a write that waits
    // for room, because that write is when a user needs a break. `write` is called under the lock. The task has ended when it is
    // returned. What ended the session comes out of it and not out of the call, as from every other terminal, so that an emulator
    // which tells of a new size without awaiting it is not thrown at.
    public ValueTask PostAsync<TState>(Action<WireBuffer, TState> write, TState state, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        lock (_gate)
        {
            if (_end is { } end)
            {
                return new ValueTask(end);
            }

            write(_filling, state);
        }

        _work.Set();
        return ValueTask.CompletedTask;
    }

    // Ends the session, and may be called any number of times. What was accepted gets its time to leave, every call that waits
    // and every later one throws an ObjectDisposedException, and the task never faults.
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                _end = TerminalReceiveBuffer.Failed(TerminalReceiveBuffer.Disposed());
            }
        }

        _received.Dispose();
        _disposing.TrySetResult();
        _work.Set();
        _space.Set();
        return new ValueTask(_closed.Task);
    }

    // The rest of a write that found another one before it or the buffer full. `turn` completes when its turn has come, and is
    // null when it has the turn already.
    private async ValueTask WriteRestAsync(
        ReadOnlyMemory<byte> data,
        TaskCompletionSource? turn,
        CancellationToken cancellationToken
    )
    {
        if (turn is not null)
        {
            using (cancellationToken.UnsafeRegister((_, token) => LeaveQueue(turn, token), null))
            {
                await turn.Task.ConfigureAwait(false);
            }
        }

        try
        {
            // The signal knows no token, so the token wakes it.
            using (cancellationToken.UnsafeRegister(static state => ((AsyncSignal)state!).Set(), _space))
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int taken = 0;
                    Task? end;
                    lock (_gate)
                    {
                        end = _end;
                        if (end is null)
                        {
                            taken = _codec.Encode(data.Span, _filling, SendLimit);
                        }
                    }

                    if (end is not null)
                    {
                        await end.ConfigureAwait(false);
                    }

                    if (taken > 0)
                    {
                        _work.Set();
                    }

                    data = data[taken..];
                    if (data.IsEmpty)
                    {
                        return;
                    }

                    await _space.WaitAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            PassTurnOn();
        }
    }

    // The token of a write that waits for its turn has fired. One whose turn has come by now has left the queue, and finds out by
    // itself.
    private void LeaveQueue(TaskCompletionSource turn, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_turns.Remove(turn))
            {
                return;
            }
        }

        turn.SetCanceled(cancellationToken);
    }

    private void PassTurnOn()
    {
        TaskCompletionSource? next;
        lock (_gate)
        {
            next = _turns.First?.Value;
            _hasWriter = next is not null;
            if (next is not null)
            {
                _turns.RemoveFirst();
            }
        }

        next?.SetResult();
    }

    // Returns null at the end of the stream, and also when it is decided that the session has ended, for what is met after that
    // is the closing's own doing and nobody asks for it.
    private async Task<RemoteException?> ReceiveAsync()
    {
        byte[] data = RemoteBuffers.Rent(ReadLength);
        try
        {
            while (true)
            {
                int read = await _stream.ReadAsync(data.AsMemory(0, ReadLength), CancellationToken.None).ConfigureAwait(false);
                if (read == 0)
                {
                    return null;
                }

                int length;
                bool hasAnswered;
                RemoteException? breach;
                lock (_gate)
                {
                    if (_isOver)
                    {
                        return null;
                    }

                    // In place, so what is left in front is the text.
                    length = _codec.Decode(data.AsSpan(0, read), _filling);
                    breach = _codec.Breach ?? CheckAnswers();
                    hasAnswered = _filling.Length > 0;
                }

                TerminalLog.Received(_dialer, read);
                if (hasAnswered)
                {
                    _work.Set();
                }

                // The text before a breach counts, that of this read included.
                bool hasRoom = _received.Append(data.AsSpan(0, length));

                // A logger may have taken so long that the disposal has not waited for it, and then none of
                // what follows is wanted.
                if (IsOver())
                {
                    return null;
                }

                _decoded?.Invoke();
                if (breach is not null)
                {
                    return breach;
                }

                if (!hasRoom)
                {
                    await _received.WaitForRoomAsync().ConfigureAwait(false);

                    // Nothing more is asked of a stream that is being closed.
                    if (IsOver())
                    {
                        return null;
                    }
                }
            }
        }
        catch (Exception e)
        {
            return FailureOf(e, "reading");
        }
        finally
        {
            // Not before the read has really ended, however long a stream that ignores its closing takes: it writes into the
            // array.
            RemoteBuffers.Return(data, clear: true);
        }
    }

    // Returns when a write has failed, when the session or the far end has ended, or when the terminal is disposed and everything
    // that was accepted has left.
    private async Task SendAsync()
    {
        try
        {
            while (true)
            {
                bool isLast;
                long answers;
                lock (_gate)
                {
                    if (_isOver || _isSendingOver)
                    {
                        return;
                    }

                    isLast = _isDisposed;
                    answers = _codec.Answers;
                    (_filling, _leaving) = (_leaving, _filling);
                }

                if (_leaving.Length > 0)
                {
                    _space.Set();

                    // In one call, and flushed: the stream may be the application's own and hold back what it is given.
                    await _stream.WriteAsync(_leaving.Memory, CancellationToken.None).ConfigureAwait(false);
                    await _stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                    TerminalLog.Sent(_dialer, _leaving.Length);
                    _leaving.Reset();
                    lock (_gate)
                    {
                        _answersWritten = answers;
                    }
                }
                else if (isLast)
                {
                    return;
                }
                else
                {
                    await _work.WaitAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception e)
        {
            RemoteException failure = FailureOf(e, "writing");
            lock (_gate)
            {
                _writeError = e;
                _writeFailure = failure;
                if (_isSendingOver)
                {
                    // The far end has closed, and that this side then closes the stream is perhaps all that the write has met.
                    // Whoever waits for room is told how the session has ended, as soon as that is decided, and not of a link
                    // that was lost.
                    return;
                }

                _end ??= TerminalReceiveBuffer.Failed(failure);
                _filling.Reset();
            }

            _space.Set();
        }
    }

    // Waits until one of the loops has ended or the terminal is disposed, finds out how the session has ended and ends it.
    private async Task WatchAsync()
    {
        Task disposing = _disposing.Task;
        Task news = Task.WhenAny(_receiving, _sending, disposing);
        await news.ConfigureAwait(false);
        if (!_receiving.IsCompleted && !disposing.IsCompleted)
        {
            // A write has failed, which says little. What the far end sent before it left has perhaps arrived and was not read
            // yet, and behind it stands how it left. Closing the stream now would throw both away, so the receive loop goes on
            // for a while, whether or not the application reads.
            _received.RaiseMark();
            news = Task.WhenAny(_receiving, disposing);
            await news.WaitAsync(Grace, _dialer.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        Task? closing = null;
        if (disposing.IsCompleted)
        {
            // What was accepted gets its time to leave. After a write that failed the send loop has ended, and this takes none.
            await _sending.WaitAsync(Grace, _dialer.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        else if (_receiving.IsCompleted && _receiving.Result is null)
        {
            // The far end sends no more. A write that is under way may be about to say that this was no orderly end, and closing
            // the stream ends it one way or the other.
            StopSending();
            closing = Task.Run(CloseStreamAsync);
            news = Task.WhenAny(_sending, disposing);
            await news.WaitAsync(Grace, _dialer.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        RemoteException? cause = Decide(out bool isDisposed);
        closing ??= Task.Run(CloseStreamAsync);
        _work.Set();
        _space.Set();
        _received.End(cause);
        TerminalLog.Ended(_dialer, cause, isDisposed);
        if (cause is null)
        {
            _completion.SetResult(default);
        }
        else
        {
            _completion.SetException(cause);

            // Perhaps nobody waits for it, and then it is no unobserved exception.
            _ = _completion.Task.Exception;
        }

        // A loop whose stream does not end its call is left behind, and with it what that call may still use.
        Task loops = Task.WhenAll(_receiving, _sending);
        Task all = Task.WhenAll(loops, closing);
        await all.WaitAsync(Grace, _dialer.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (loops.IsCompleted)
        {
            _codec.Dispose();
            _filling.Dispose();
            _leaving.Dispose();
        }

        _closed.SetResult();
    }

    private bool IsOver()
    {
        lock (_gate)
        {
            return _isOver;
        }
    }

    private void StopSending()
    {
        lock (_gate)
        {
            _isSendingOver = true;
        }

        _work.Set();
    }

    // How the session has ended, null when in order. What the receive loop met is the cause, whether or not a write failed. When
    // it met nothing in its time, the write that failed is. And when it met the end of the stream, that is an orderly end, unless
    // the write shows a reset.
    private RemoteException? Decide(out bool isDisposed)
    {
        bool hasReceived = _receiving.IsCompleted;
        RemoteException? met = hasReceived ? _receiving.Result : null;
        lock (_gate)
        {
            _isOver = true;
            isDisposed = _isDisposed;
            if (isDisposed)
            {
                return null;
            }

            RemoteException? cause = met ?? (!hasReceived || ShowsReset(_writeError) ? _writeFailure : null);

            // A write that failed before the far end had closed has said so already, and stays the reason when it is the cause.
            if (_end is null || cause != _writeFailure)
            {
                _end = TerminalReceiveBuffer.Failed(
                    cause
                        ?? new RemoteConnectionException(
                            $"The far end has closed the {_dialer.Protocol} session with {_dialer.Endpoint}.",
                            isTransient: false,
                            _dialer.Endpoint
                        )
                );
            }

            return cause;
        }
    }

    // Linux reports a reset once, to whichever call comes first, and behind a write that took the report a read returns 0, as if
    // the far end had closed in order. A write to one that has really closed in order fails there with Shutdown, and one that the
    // closing of the stream has ended with OperationAborted. A connection of this module that the stream runs through reports
    // its end to the read as well.
    private static bool ShowsReset(Exception? error) =>
        error is not null and not RemoteException
        && TerminalLog.CodeOf(error) is not (null or SocketError.Shutdown or SocketError.OperationAborted);

    // On the pool, for a stream may block the thread that closes it. Not Dispose: a route that made a connection of its own for
    // the stream ends that one with it.
    private async Task CloseStreamAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            TerminalLog.CloseFailed(_dialer, e);
        }
    }

    // One of this module's own comes from a connection that the stream runs through, and passes as it is.
    private RemoteException FailureOf(Exception error, string doing) =>
        error as RemoteException
        ?? new RemoteConnectionException(
            $"The connection to {_dialer.Endpoint} broke while {doing}: {TerminalLog.ReasonOf(error)}.",
            isTransient: true,
            _dialer.Endpoint,
            error
        );

    // Under the lock, after Decode. A far end that asks without end and does not read must not pile up answers here. Once a write
    // has failed no answer leaves any more, so they are dropped.
    private RemoteProtocolException? CheckAnswers()
    {
        if (_writeFailure is not null)
        {
            _filling.Reset();
            return null;
        }

        int limit = _dialer.Limits.MaxPendingReplies;
        return _codec.Answers - _answersWritten > limit
            ? RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxPendingReplies), limit, _dialer.Endpoint)
            : null;
    }
}
