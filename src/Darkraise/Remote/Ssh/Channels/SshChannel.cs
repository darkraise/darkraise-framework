using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Channels;

// One channel. Three parties meet in it: its user, whose calls may come from any thread; the receiving loop, in the methods
// that start with On; and the sending loop, in Take. What they share is guarded by the channel's one lock. How that goes
// together with the multiplexer stands at SshChannelMultiplexer.
//
// Whatever ends the channel, or a part of it, first changes the state under the lock and then ends those who wait, after
// leaving it. A later call finds the state and gets the same answer, so nobody waits for something that has already happened.
[Experimental("DRREMOTE001")]
internal sealed class SshChannel : IAsyncDisposable
{
    // SSH_EXTENDED_DATA_STDERR, the one type of extended data that RFC 4254 section 5.2 defines.
    private const uint StandardError = 1;

    private readonly Lock _gate = new();
    private readonly SshChannelMultiplexer _multiplexer;
    private readonly string _type;

    // What the message of a refusal calls the channel, or null for its type.
    private readonly string? _what;

    private readonly bool _mergesErrors;
    private readonly IRemoteByteSink? _sink;

    // The first is null when a sink takes the data, the second unless the error output is kept apart.
    private readonly SshChannelReceiveBuffer? _output;
    private readonly SshChannelReceiveBuffer? _errors;

    private readonly SshChannelReceiveWindow _window;
    private readonly SshChannelSendQueue _sends;
    private readonly SshChannelRequests<bool> _requests;

    // This side's open, or null when the peer has opened the channel.
    private readonly SshChannelRequest<SshChannel>? _open;
    private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private State _state;

    // The caller of OpenAsync left while the peer was asked, so the channel is closed as soon as it is open.
    private bool _isAbandoned;

    // The peer's number for the channel, known once the peer has confirmed it or when it has opened it.
    private uint _peerId;

    // The channel is in the ready queue, or its turn is under way, or somebody is about to put it into the queue.
    private bool _isReady;

    // The failures this side owes the peer for its requests.
    private int _owedFailures;

    // This side's CLOSE is the next message, or has left. No write and no request waits any more.
    private bool _isClosing;
    private bool _isCloseSent;

    private bool _hasPeerEof;
    private bool _hasPeerClose;
    private bool _isDisposed;

    // The channel no longer counts against the limits.
    private bool _hasLeft;

    private TerminalExit _exit;

    // Why the connection ended, once it has.
    private SshChannelEnd? _end;

    // `open` is the channel's CHANNEL_OPEN, still without its id and window.
    public SshChannel(
        SshChannelMultiplexer multiplexer,
        uint id,
        string type,
        string? what,
        int window,
        byte[] open,
        SshErrorOutput errorOutput,
        IRemoteByteSink? sink
    )
        : this(multiplexer, id, type, window, errorOutput, sink)
    {
        SshChannelMessages.SetOpener(open, id, window);
        _what = what;
        _open = new SshChannelRequest<SshChannel>(open, wantsAnswer: true, _ => WithdrawOpen());
    }

    // The channel of an offer. It is in use from here on, and Confirm tells the peer so.
    public SshChannel(SshChannelMultiplexer multiplexer, uint id, SshChannelOffer offer)
        : this(multiplexer, id, offer.ChannelType, offer.Window, SshErrorOutput.Discard, sink: null)
    {
        _state = State.Accepted;
        _peerId = offer.PeerId;
        _sends.Start(offer.PeerWindow, LongestPacket(offer.PeerPacket));
    }

    private SshChannel(
        SshChannelMultiplexer multiplexer,
        uint id,
        string type,
        int window,
        SshErrorOutput errorOutput,
        IRemoteByteSink? sink
    )
    {
        Id = id;
        _multiplexer = multiplexer;
        _type = type;
        _mergesErrors = errorOutput == SshErrorOutput.Merge;
        _sink = sink;
        _output = sink is null ? new SshChannelReceiveBuffer(_gate) : null;
        _errors = errorOutput == SshErrorOutput.Separate ? new SshChannelReceiveBuffer(_gate) : null;
        _window = new SshChannelReceiveWindow(
            multiplexer.Budget,
            multiplexer.RoundTrip,
            window,
            multiplexer.Link.Limits.MaxChannelWindow
        );
        _sends = new SshChannelSendQueue(this);
        _requests = new SshChannelRequests<bool>(_gate);
    }

    private enum State
    {
        // CHANNEL_OPEN has not left yet.
        Unsent,

        // It has left, and the peer has not answered.
        Opening,

        // The peer has opened the channel, and CHANNEL_OPEN_CONFIRMATION has not left yet. It can be used like an open one, for
        // what it sends leaves behind that; but the peer does not know its id, so nothing can come for it.
        Accepted,
        Open,

        // The id names this channel no longer: the open was withdrawn or refused, or both sides have closed. What it has
        // received can still be read.
        Gone,
    }

    // This side's number for the channel.
    public uint Id { get; }

    // A sink takes the data, so ReadAsync has none to give.
    public bool HasSink => _sink is not null;

    // How the far end has ended, once the channel has closed. It faults when the connection ended before that.
    public Task<TerminalExit> Completion => _completion.Task;

    // Puts CHANNEL_OPEN into the ready queue. The task brings the channel when the peer has confirmed it.
    public Task<SshChannel> OpenAsync(CancellationToken cancellationToken)
    {
        _open!.CancelWith(cancellationToken);
        bool isReady;
        lock (_gate)
        {
            isReady = MarkReady();
        }

        EnqueueIf(isReady);
        return _open.Answer;
    }

    // Puts CHANNEL_OPEN_CONFIRMATION into the ready queue, for the channel of an offer. Called once.
    public void Confirm()
    {
        bool isReady;
        lock (_gate)
        {
            isReady = MarkReady();
        }

        // Ahead of the packet, so that no line about the channel comes before this one.
        SshChannelLog.Opened(_multiplexer.Link, Id, _type);
        EnqueueIf(isReady);
    }

    // The next of the peer's data, or 0 at its end. One read at a time. A read that was cancelled has taken nothing.
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        ReadAsync(_output, buffer, cancellationToken);

    // The same for the error output of a channel that was opened with SshErrorOutput.Separate.
    public ValueTask<int> ReadErrorAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        ReadAsync(_errors, buffer, cancellationToken);

    // Done when every byte is in a packet. Writes leave in the order in which they were made. The memory is read until the task
    // has ended, in whatever way, and not afterwards. What a cancelled write has sent stays sent.
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
        WriteAsync(data, isEof: false, cancellationToken);

    // Ends this side's data, behind the writes made before. Done when the EOF is in a packet, which may be so already.
    public ValueTask SendEofAsync(CancellationToken cancellationToken) =>
        WriteAsync(ReadOnlyMemory<byte>.Empty, isEof: true, cancellationToken);

    // The same for one who neither waits nor wants to hear that the channel has ended before.
    public void SendEof()
    {
        bool isReady;
        lock (_gate)
        {
            if (_sends.IsEofSent || IsOver)
            {
                return;
            }

            _sends.Add(ReadOnlyMemory<byte>.Empty, isEof: true);
            isReady = MarkReady();
        }

        EnqueueIf(isReady);
    }

    // Sends a request and returns whether the peer has granted it. The message is queued before this returns, so requests leave
    // in the order of the calls.
    public Task<bool> RequestAsync(string type, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken) =>
        RequestAsync(type, wantsReply: true, extra.Span, cancellationToken);

    // Sends a request that the peer does not answer. Done when it is in a packet.
    public ValueTask NotifyAsync(string type, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken) =>
        new(RequestAsync(type, wantsReply: false, extra.Span, cancellationToken));

    // Closes the channel. It does not wait for the peer, never throws, and may be called again and from any thread.
    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }

    public void Close()
    {
        Waiting waiting;
        TerminalExit exit;
        bool sendsClose;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _isClosing = true;
            _window.Stop();
            waiting = TakeWaiting(sends: true);
            _output?.Stop();
            _errors?.Stop();
            LeaveWhenDrained();
            exit = _exit;
            sendsClose = MarkClosing();
        }

        EnqueueIf(sendsClose);
        ObjectDisposedException disposed = Disposed();
        waiting.EndReads(disposed);
        waiting.FailSends(disposed);
        _completion.TrySetResult(exit);
    }

    // The reader of the data, or of the error output, has left for good. What it has not read and what is still to come is
    // dropped and its window given back, so that the rest of the channel goes on.
    public void StopReading(bool errors)
    {
        SshChannelReceiveBuffer? buffer = errors ? _errors : _output;
        if (buffer is null)
        {
            return;
        }

        bool endsRead;
        bool isReady;
        lock (_gate)
        {
            if (buffer.IsStopped)
            {
                return;
            }

            _window.Discard(buffer.Length);
            endsRead = buffer.TryEndWait();
            buffer.Stop();
            LeaveWhenDrained();
            isReady = MarkReady();
        }

        if (endsRead)
        {
            buffer.Fail(Disposed());
        }

        EnqueueIf(isReady);
    }

    // The peer has confirmed the channel (CHANNEL_OPEN_CONFIRMATION): its id, its window and the most data in one packet.
    internal void OnConfirmed(uint peerId, uint window, uint packet)
    {
        bool isAbandoned;
        lock (_gate)
        {
            ExpectState(State.Opening, "CHANNEL_OPEN_CONFIRMATION");
            _state = State.Open;
            _peerId = peerId;
            _sends.Start(window, LongestPacket(packet));
            _window.Start();
            isAbandoned = _isAbandoned;
        }

        _multiplexer.RoundTrip.Measure(_open!.SentAt);
        SshChannelLog.Opened(_multiplexer.Link, Id, _type);
        if (isAbandoned)
        {
            Close();
        }
        else
        {
            _open.Complete(this);
        }
    }

    // The peer has refused the channel (CHANNEL_OPEN_FAILURE). The text is the peer's.
    internal void OnRefused(uint code, ReadOnlySpan<byte> text)
    {
        lock (_gate)
        {
            ExpectState(State.Opening, "CHANNEL_OPEN_FAILURE");
            SetGone();
        }

        _multiplexer.Release(this);
        _multiplexer.RoundTrip.Measure(_open!.SentAt);
        SshChannelOpenFailure? reason = code is >= 1 and <= 4 ? (SshChannelOpenFailure)code : null;
        bool isSession = _type == "session";
        string why = reason switch
        {
            SshChannelOpenFailure.AdministrativelyProhibited => "it does not allow it",

            // What OpenSSH answers to one session more than it allows.
            SshChannelOpenFailure.ConnectFailed when isSession => "it could not start another one",
            SshChannelOpenFailure.ConnectFailed => _what is null ? "it could not reach the target" : "it could not reach it",
            SshChannelOpenFailure.UnknownChannelType => "it does not know the type",
            SshChannelOpenFailure.ResourceShortage => "it has no room for another one",
            _ => string.Create(CultureInfo.InvariantCulture, $"it gave the reason {code}"),
        };
        string message = isSession
            ? $"The server did not open a session, because {why}. Servers limit the sessions of one connection."
            : $"The server did not open {_what ?? $"a channel of the type {_type}"}, because {why}.";
        string words = text.IsEmpty ? "" : $" It says: {RemoteText.Escape(text)}";
        _open.Fail(new SshChannelException(message + words, reason, _multiplexer.Link.Endpoint));
    }

    // The peer takes more (CHANNEL_WINDOW_ADJUST). Nobody is there to be told when the channel is not open.
    internal void OnWindowAdjust(uint bytes)
    {
        bool isReady;
        lock (_gate)
        {
            if (_state != State.Open || _isClosing)
            {
                return;
            }

            if (!_sends.TryAdjust(bytes))
            {
                throw _multiplexer.Breach(Id, "raised the window past 2^32 - 1");
            }

            isReady = MarkReady();
        }

        EnqueueIf(isReady);
    }

    // CHANNEL_DATA, whose type is null, or CHANNEL_EXTENDED_DATA.
    internal void OnData(ReadOnlySpan<byte> data, uint? extendedType)
    {
        SshChannelReceiveBuffer? buffer = null;
        IRemoteByteSink? sink = null;
        int handed = 0;
        bool isReady;
        bool isUsedUp;
        lock (_gate)
        {
            ExpectReceiving(extendedType is null ? "CHANNEL_DATA" : "CHANNEL_EXTENDED_DATA");
            if (_hasPeerEof)
            {
                throw _multiplexer.Breach(Id, "sent data behind its own EOF");
            }

            if (!_window.TryReceive(data.Length))
            {
                throw _multiplexer.Breach(Id, "sent more data than the window allows");
            }

            // What comes after this side has closed is counted and dropped. An empty packet must wake nobody, because a read
            // that ends with 0 says that the data has ended.
            if (_isClosing || data.IsEmpty)
            {
                return;
            }

            if (extendedType is null || (extendedType == StandardError && _mergesErrors))
            {
                buffer = _output;
                sink = _sink;
            }
            else if (extendedType == StandardError)
            {
                buffer = _errors;
            }

            if (buffer is { IsStopped: false })
            {
                handed = buffer.Append(data);
                if (handed > 0)
                {
                    _window.Consume(handed, waited: true);
                }
            }
            else if (sink is null)
            {
                _window.Discard(data.Length);
            }

            isUsedUp = _window.IsUsedUp;
            isReady = MarkReady();
        }

        if (handed > 0)
        {
            buffer!.Complete(handed);
        }

        if (sink is not null)
        {
            // Without the lock, because the sink may write to the channel or close it.
            sink.OnData(data);
            lock (_gate)
            {
                _window.Consume(data.Length, waited: true);
                isUsedUp = _window.IsUsedUp;
                isReady |= MarkReady();
            }
        }

        EnqueueIf(isReady);
        if (isUsedUp)
        {
            SshChannelLog.OwnWindowUsedUp(_multiplexer.Link, Id);
        }
    }

    // The peer sends no more data (CHANNEL_EOF). A second one says nothing new.
    internal void OnEof()
    {
        Waiting waiting;
        bool endsSink;
        lock (_gate)
        {
            ExpectReceiving("CHANNEL_EOF");
            if (_hasPeerEof)
            {
                return;
            }

            endsSink = IsSinkOpen;
            _hasPeerEof = true;
            _window.Stop();
            waiting = TakeWaiting(sends: false);
        }

        waiting.EndReads(null);
        if (endsSink)
        {
            _sink!.OnEnd(null);
        }
    }

    // The peer has closed the channel (CHANNEL_CLOSE). This side answers with its own CLOSE, unless that has left already.
    internal void OnClose()
    {
        Waiting waiting;
        TerminalExit exit;
        bool endsSink;
        bool isGone;
        bool sendsClose;
        lock (_gate)
        {
            ExpectReceiving("CHANNEL_CLOSE");
            endsSink = IsSinkOpen;
            _hasPeerClose = true;
            _isClosing = true;
            _window.Stop();
            waiting = TakeWaiting(sends: true);
            isGone = _isCloseSent;
            if (isGone)
            {
                SetGone();
            }

            exit = _exit;
            sendsClose = MarkClosing();
        }

        if (isGone)
        {
            _multiplexer.Release(this);
        }

        EnqueueIf(sendsClose);
        waiting.EndReads(null);
        waiting.FailSends(ClosedByPeer());
        if (endsSink)
        {
            _sink!.OnEnd(null);
        }

        _completion.TrySetResult(exit);
        SshChannelLog.Closed(_multiplexer.Link, Id, _type);
    }

    // The peer asks for something (CHANNEL_REQUEST). `exit` is what an exit-status or an exit-signal said, and empty for any
    // other request: none of those means anything here. One that wants an answer gets a failure, unless this side has closed.
    internal void OnRequest(TerminalExit exit, bool wantsReply)
    {
        bool isReady;
        lock (_gate)
        {
            if (_state != State.Open || _hasPeerClose)
            {
                return;
            }

            _exit = new TerminalExit(exit.ExitCode ?? _exit.ExitCode, exit.Signal ?? _exit.Signal);
            if (!wantsReply || _isClosing)
            {
                return;
            }

            _multiplexer.Owe();
            _owedFailures++;
            isReady = MarkReady();
        }

        EnqueueIf(isReady);
    }

    // The peer has answered the oldest request (CHANNEL_SUCCESS or CHANNEL_FAILURE). When none waits the answer is dropped.
    internal void OnReply(bool isSuccess)
    {
        SshChannelRequest<bool>? request;
        lock (_gate)
        {
            request = _requests.TakeAnswered();
        }

        if (request is not null)
        {
            _multiplexer.RoundTrip.Measure(request.SentAt);
            request.Complete(isSuccess);
        }
    }

    // The connection has ended, and the channel with it, unless that had closed before. What it has received can still be read.
    internal void OnConnectionEnded(SshChannelEnd end)
    {
        RemoteException cause = end.Cause;
        Waiting waiting;
        bool wasOpen;
        bool endsSink;
        lock (_gate)
        {
            if (_state == State.Gone)
            {
                return;
            }

            _end = end;
            wasOpen = _state is State.Open or State.Accepted;
            endsSink = wasOpen && IsSinkOpen;
            waiting = TakeWaiting(sends: true);
            if (!wasOpen)
            {
                SetGone();
            }
        }

        if (!wasOpen)
        {
            _open!.FailLike(end.Opens);
            return;
        }

        waiting.EndReads(cause);
        waiting.FailSends(cause);
        if (endsSink)
        {
            _sink!.OnEnd(cause);
        }

        if (_completion.TrySetFromTask(end.Completions))
        {
            // Nobody may be awaiting it.
            _ = _completion.Task.Exception;
        }
    }

    // Writes the channel's next message into the destination and returns its length, or 0 when it had nothing for a packet.
    internal int Take(Span<byte> destination, out SshChannelTurn turn)
    {
        SshChannelWrite? written = null;
        SshChannelRequest<bool>? sent = null;
        bool isData = false;
        bool isUsedUp = false;
        bool isGone = false;
        int length;
        lock (_gate)
        {
            if (!IsSendable)
            {
                // It was closed, or its write withdrawn, after it had gone into the queue.
                _isReady = false;
                turn = SshChannelTurn.Over;
                return 0;
            }

            if (_state == State.Unsent)
            {
                _state = State.Opening;
                length = _open!.Write(destination, _multiplexer.RoundTrip.Now);
            }
            else if (_state == State.Accepted)
            {
                _state = State.Open;
                length = SshChannelMessages.WriteOpenConfirmation(
                    destination,
                    _peerId,
                    Id,
                    _window.Size,
                    _multiplexer.Limits.MaxChannelPacketLength
                );
                _window.Start();
            }
            else if (_window.HasAdjustment)
            {
                length = SshChannelMessages.WriteWindowAdjust(destination, _peerId, _window.TakeAdjustment());
            }
            else if (_owedFailures > 0)
            {
                _owedFailures--;
                _multiplexer.Pay();
                length = SshChannelMessages.WriteId(destination, SshMessage.ChannelFailure, _peerId);
            }
            else if (_requests.HasUnsent)
            {
                sent = _requests.Send(destination, _multiplexer.RoundTrip.Now, out length);
            }
            else if (!_isClosing)
            {
                length = _sends.Send(destination, _peerId, out written, out isData);
                isUsedUp = isData && _sends.IsWindowUsedUp;
            }
            else
            {
                length = SshChannelMessages.WriteId(destination, SshMessage.ChannelClose, _peerId);
                _isCloseSent = true;
                isGone = _hasPeerClose;
                if (isGone)
                {
                    SetGone();
                }
            }

            _isReady = IsSendable;
            turn =
                !_isReady ? SshChannelTurn.Over
                : isData ? SshChannelTurn.Again
                : SshChannelTurn.GoesOn;
        }

        written?.Complete(0);
        if (sent is { WantsAnswer: false })
        {
            sent.Complete(true);
        }

        if (isGone)
        {
            _multiplexer.Release(this);
        }

        if (isUsedUp)
        {
            SshChannelLog.PeerWindowUsedUp(_multiplexer.Link, Id);
        }

        return length;
    }

    // The token of a write has fired.
    internal void Cancel(SshChannelWrite write, CancellationToken cancellationToken)
    {
        bool isReady;
        lock (_gate)
        {
            if (!_sends.TryRemove(write))
            {
                return;
            }

            // An EOF may stand behind it, which waits for no window.
            isReady = MarkReady();
        }

        write.Fail(new OperationCanceledException(cancellationToken));
        EnqueueIf(isReady);
    }

    internal void Reuse(SshChannelWrite write) => _sends.Reuse(write);

    private ValueTask<int> ReadAsync(
        SshChannelReceiveBuffer? source,
        Memory<byte> destination,
        CancellationToken cancellationToken
    )
    {
        if (source is null)
        {
            return ValueTask.FromException<int>(
                new InvalidOperationException("The channel does not keep this output for a reader.")
            );
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<int>(cancellationToken);
        }

        int length = 0;
        bool isReady = false;
        lock (_gate)
        {
            if (_isDisposed || source.IsStopped)
            {
                return ValueTask.FromException<int>(Disposed());
            }

            if (destination.IsEmpty)
            {
                return ValueTask.FromResult(0);
            }

            if (source.Length > 0)
            {
                length = source.Read(destination.Span);
                _window.Consume(length, waited: false);
                LeaveWhenDrained();
                isReady = MarkReady();
            }
            else if (_hasPeerEof || _hasPeerClose)
            {
                return ValueTask.FromResult(0);
            }
            else if (_end is not null)
            {
                return new ValueTask<int>(_end.Reads);
            }
            else if (!source.TryWait(destination))
            {
                return ValueTask.FromException<int>(
                    new InvalidOperationException("Another read is waiting. An output of a channel has one reader at a time.")
                );
            }
        }

        if (length > 0)
        {
            EnqueueIf(isReady);
            return ValueTask.FromResult(length);
        }

        var task = new ValueTask<int>(source, source.Version);
        source.CancelWith(cancellationToken);
        return task;
    }

    private ValueTask WriteAsync(ReadOnlyMemory<byte> data, bool isEof, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        SshChannelWrite write;
        bool isReady;
        lock (_gate)
        {
            if (IsOver)
            {
                return new ValueTask(FailedSend());
            }

            if (!isEof && _sends.HasEof)
            {
                return ValueTask.FromException(
                    new InvalidOperationException("This side has ended its data. Nothing can be written behind that.")
                );
            }

            if (isEof ? _sends.IsEofSent : data.IsEmpty)
            {
                return ValueTask.CompletedTask;
            }

            write = _sends.Add(data, isEof);
            isReady = MarkReady();
        }

        var task = new ValueTask(write, write.Version);
        write.CancelWith(cancellationToken);
        EnqueueIf(isReady);
        return task;
    }

    private Task<bool> RequestAsync(string type, bool wantsReply, ReadOnlySpan<byte> extra, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(type);
        byte[] message = SshChannelMessages.Request(_peerId, type, wantsReply, extra);
        var request = new SshChannelRequest<bool>(message, wantsReply, _requests.Withdraw);
        request.CancelWith(cancellationToken);
        Task<bool>? failed = null;
        bool isReady = false;
        lock (_gate)
        {
            if (IsOver)
            {
                failed = FailedSend();
            }
            else
            {
                _requests.Add(request);
                isReady = MarkReady();
            }
        }

        if (failed is not null)
        {
            request.FailLike(failed);
        }

        EnqueueIf(isReady);
        return request.Answer;
    }

    // The token of the open has fired. False when the channel is open already, for then the caller gets it.
    private bool WithdrawOpen()
    {
        lock (_gate)
        {
            if (_state == State.Opening)
            {
                _isAbandoned = true;
                return true;
            }

            if (_state != State.Unsent)
            {
                return false;
            }

            SetGone();
        }

        _multiplexer.Release(this);
        return true;
    }

    // Called without the lock, with what MarkReady or MarkClosing returned under it.
    private void EnqueueIf(bool isReady)
    {
        if (isReady)
        {
            _multiplexer.Enqueue(this);
        }
    }

    // The most data that one packet to the peer may carry: what it takes, but no more than this side sends.
    private int LongestPacket(uint peerPacket) => (int)Math.Min(peerPacket, (uint)_multiplexer.Limits.MaxChannelPacketLength);

    private SshChannelException ClosedByPeer() =>
        new("The channel is closed: the server has closed it.", reason: null, _multiplexer.Link.Endpoint);

    private static ObjectDisposedException Disposed() => new(nameof(SshChannel));

    // Everything from here on is called under the lock, but for the members of Waiting.

    private bool IsSendable =>
        _end is null
        && _state switch
        {
            State.Unsent or State.Accepted => true,
            State.Open => _window.HasAdjustment
                || _owedFailures > 0
                || _requests.HasUnsent
                || (_isClosing ? !_isCloseSent : _sends.CanSend),
            _ => false,
        };

    private bool IsSinkOpen => _sink is not null && !_isDisposed && !_hasPeerEof && !_hasPeerClose;

    // Nothing more of the user can be sent.
    private bool IsOver => _isDisposed || _hasPeerClose || _end is not null;

    // Whether the caller has to put the channel into the ready queue, once it has left the lock.
    private bool MarkReady()
    {
        if (_isReady || !IsSendable)
        {
            return false;
        }

        _isReady = true;
        return true;
    }

    // The same at the end of the channel, when nothing but this side's CLOSE may be left to send. A server counts the channel
    // until it has that, so whoever hears of the end and opens the next channel must find the CLOSE ahead of him. The mark
    // alone does not say so: somebody may have set it and not have queued the channel yet, and a channel whose turn has ended
    // with a packet goes behind all that was queued since. So the channel is queued again, and the last of its places is passed
    // over, because nothing is left by then.
    private bool MarkClosing()
    {
        bool isSendable = IsSendable;
        _isReady |= isSendable;
        return isSendable;
    }

    // How a write or a request fails that comes when IsOver.
    private Task<bool> FailedSend() =>
        _isDisposed ? Task.FromException<bool>(Disposed())
        : _hasPeerClose ? Task.FromException<bool>(ClosedByPeer())
        : _end!.Sends;

    // Takes out the reads that wait and, with `sends`, the writes and the requests.
    private Waiting TakeWaiting(bool sends) =>
        new(
            _output is not null && _output.TryEndWait() ? _output : null,
            _errors is not null && _errors.TryEndWait() ? _errors : null,
            sends ? _sends.TakeAll() : [],
            sends ? _requests.TakeAll() : []
        );

    private void ExpectState(State state, string message)
    {
        if (_state != state)
        {
            throw _multiplexer.NotInState(message, Id);
        }
    }

    // DATA, EXTENDED_DATA, EOF and CLOSE are for a channel that is open and that the peer has not closed.
    private void ExpectReceiving(string message)
    {
        ExpectState(State.Open, message);
        if (_hasPeerClose)
        {
            throw _multiplexer.NotInState(message, Id);
        }
    }

    // The id is free again. The caller tells the multiplexer so, once it has left the lock.
    private void SetGone()
    {
        _state = State.Gone;
        LeaveWhenDrained();
    }

    // The channel counts as long as something of it is left to be read, so that a server cannot pile up closed channels that
    // still hold data.
    private void LeaveWhenDrained()
    {
        if (_state == State.Gone && !_hasLeft && _output is null or { Length: 0 } && _errors is null or { Length: 0 })
        {
            _hasLeft = true;
            _multiplexer.Budget.Leave(_window.Size);
        }
    }

    // Those who waited when something ended. They were taken out under the lock and are ended after it was left.
    private readonly record struct Waiting(
        SshChannelReceiveBuffer? Output,
        SshChannelReceiveBuffer? Errors,
        SshChannelWrite[] Writes,
        SshChannelRequest<bool>[] Requests
    )
    {
        // Without an error the data has ended in order, and the reads end with 0.
        public void EndReads(Exception? error)
        {
            EndRead(Output, error);
            EndRead(Errors, error);
        }

        public void FailSends(Exception error)
        {
            foreach (SshChannelWrite write in Writes)
            {
                write.Fail(error);
            }

            foreach (SshChannelRequest<bool> request in Requests)
            {
                request.Fail(error);
            }
        }

        private static void EndRead(SshChannelReceiveBuffer? buffer, Exception? error)
        {
            if (error is null)
            {
                buffer?.Complete(0);
            }
            else
            {
                buffer?.Fail(error);
            }
        }
    }
}
