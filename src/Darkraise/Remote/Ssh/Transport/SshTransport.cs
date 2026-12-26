using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// The transport of one SSH connection (RFC 4253): packets over a stream, the key exchanges, the keep-alive, and an orderly end.
//
// Threads. Two loops run as long as the connection lasts. The receive loop owns the SshTransportReceiver: what has arrived, the
// cipher that opens it, where the peer stands in a key exchange, and that exchange with its secrets. The send loop owns the
// SshTransportSender: the output buffer, the cipher that seals it and the sequence number. Nobody else touches either, and each
// loop disposes its own when it ends, so no cipher is disposed while it is used. The receive loop never waits for the stream to
// take something: what it has to say goes into the outbox, and _signal wakes the send loop. CloseAsync is a third flow, which
// sleeps until something decides that the connection ends. Timers call back on the pool.
//
// The lock. _gate guards what more than one of them touches: the outbox, the notes of requests, this side's half of the key
// exchange, the handler, and how the connection ended. It is the only lock here, held for a few instructions and never during a
// call of the handler, the logger, the progress, the verifier or the stream. So a handler may call Attach and Abort under locks
// of its own, and RequestSend takes none: the order is the handler's lock first and _gate second, everywhere. A volatile field
// that two threads write is written under _gate, and read without it.
//
// Other people's code. The verifier runs on the flow of ConnectAsync, on the pool. The logger and the progress are called from
// the loops and the timers too. Nothing that waits for a task or a value task of this class continues on a loop, where it could
// wait for that very loop: every source of one continues asynchronously.
[Experimental("DRREMOTE001")]
internal sealed class SshTransport : ISshPacketLink, IAsyncDisposable
{
    // What each loop starts with. For sending it is room for four full packets: room for two halves the throughput, and all that
    // is in it goes ahead of a keystroke that is typed after it.
    internal const int BufferSize = 132 * 1024;

    // The longest payload of any message but CHANNEL_DATA, which is what every implementation takes (RFC 4253 section 6.1).
    internal const int MaxMessageLength = 32 * 1024;

    // A CHANNEL_DATA with 32 KiB of data and the 9 bytes in front of them.
    internal const int MaxDataMessageLength = 9 + MaxMessageLength;

    // RFC 4344 section 3.1.
    private const long MaxPacketsPerKey = 1L << 31;

    // The reasons of a DISCONNECT that no exception gives (RFC 4253 section 11.1).
    private const int HostKeyNotVerifiable = 9;
    private const int ByApplication = 11;

    // What the write under way and the DISCONNECT get together, what the loops get to end once the stream is disposed, and what
    // the receive loop gets to find out why a write has failed.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    private static readonly byte[] NewKeysMessage = [SshMessage.NewKeys];

    private readonly Stream _stream;
    private readonly SshTransportOptions _options;
    private readonly SshTransportReceiver _receiver;
    private readonly SshTransportSender _sender;

    // Wakes the send loop. It is set after what the loop is to find has been stored.
    private readonly AsyncSignal _signal = new();

    // Completed once it is decided that the connection ends, and once it has ended.
    private readonly TaskCompletionSource _ending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Armed when an exchange is over, when a later one becomes due, and when the user is logged in.
    private readonly ITimer _keyAgeTimer;
    private readonly ITimer _rekeyTimer;
    private readonly ITimer _keepAliveTimer;

    private Task _sending = Task.CompletedTask;
    private Task _receiving = Task.CompletedTask;
    private Task _closing = Task.CompletedTask;

    private SshTransportInfo? _info;

    // The deadline of the connect, null once ConnectAsync has returned.
    private volatile RemoteDeadline? _deadline;

    private volatile SshServerExtensions _extensions = SshServerExtensions.None;

    // When bytes last arrived, and how many keep-alive intervals in a row have brought none since. The receive loop sets both,
    // and the timer counts the second one up.
    private long _lastReceived;
    private int _silentIntervals;

    // What follows is guarded by the lock.
    private readonly Lock _gate = new();
    private readonly SshTransportOutbox _outbox;
    private readonly SshTransportRequests _requests = new();
    private volatile ISshPacketHandler? _handler;

    // The exchange under way: this side's KEXINIT, null outside one; whose NEWKEYS have passed; and when a later one became due.
    private KexInit? _ownOffer;
    private bool _ownKeysSent;
    private bool _peerKeysTaken;
    private long _rekeyDueAt;

    // What a later exchange offers, null until the first one is over.
    private KexLists? _rekeyOffer;

    // New keys are wanted, as soon as an exchange may start.
    private bool _rekeyWanted;
    private volatile bool _isAuthenticated;

    // How the connection ended: what the handler and Closed are told, null when this side closed it; what ConnectAsync throws;
    // and whether that was decided, and carried out.
    private RemoteException? _cause;
    private Exception? _failure;
    private volatile bool _hasEnded;
    private bool _isClosed;

    // Starts nothing. ConnectAsync does.
    internal SshTransport(Stream stream, SshTransportOptions options, RemoteDeadline? deadline = null)
    {
        _stream = stream;
        _options = options;
        _deadline = deadline;
        _outbox = new SshTransportOutbox(options.Limits, options.Endpoint);
        _receiver = new SshTransportReceiver(this);
        _sender = new SshTransportSender(this);
        Handshake = new SshTransportHandshake(this);
        _keyAgeTimer = CreateTimer(static state => ((SshTransport)state!).OnKeyAge());
        _rekeyTimer = CreateTimer(static state => ((SshTransport)state!).OnRekeyTimeout());
        _keepAliveTimer = CreateTimer(static state => ((SshTransport)state!).OnKeepAlive());
    }

    // What the first exchange settled.
    public SshTransportInfo Info => _info ?? throw new InvalidOperationException("The first key exchange is not over.");

    // The receive loop sets these four in the first exchange, before ConnectAsync returns, and nobody changes them later.
    public ReadOnlyMemory<byte> SessionId { get; internal set; }

    public ReadOnlyMemory<byte> HostKeyBlob { get; internal set; }

    public ReadOnlyMemory<byte> HostKeySignature { get; internal set; }

    public IReadOnlyList<string> HostKeyAlgorithms { get; internal set; } = [];

    public RemoteEndpoint Endpoint => _options.Endpoint;

    public RemoteLimits Limits => _options.Limits;

    public SshAlgorithms Algorithms => _options.Algorithms;

    public ISimpleLogger? Logger => _options.Logger;

    public TimeProvider Time => _options.Time;

    public SshServerExtensions Extensions
    {
        get => _extensions;
        internal set => _extensions = value;
    }

    public int MaxPayloadLength => MaxDataMessageLength;

    public Task Closed => _closed.Task;

    internal IHostKeyVerifier HostKeyVerifier => _options.HostKeyVerifier;

    internal SshTransportHandshake Handshake { get; }

    // The two halves, for a fuzz target that has no loops.
    internal SshTransportReceiver Receiver => _receiver;

    internal SshTransportSender Sender => _sender;

    internal ISshPacketHandler? Handler => _handler;

    // Strict key exchange: the sequence numbers start again at every NEWKEYS. The receive loop settles it for good in the first
    // exchange, before it queues the NEWKEYS at which the send loop looks at it.
    internal bool IsStrict { get; set; }

    // The peer's first NEWKEYS has passed, so what it sends is authenticated. The receive loop alone uses it.
    internal bool HasPeerKeys { get; private set; }

    internal bool IsAuthenticated => _isAuthenticated;

    internal bool HasEnded => _hasEnded;

    // Completes when it is decided that the connection ends, which is before it has ended.
    internal Task Ending => _ending.Task;

    // What a failure names: the phase of the connect, then the login, and null once the user is logged in.
    internal RemotePhase? Phase => _deadline?.Phase ?? (_isAuthenticated ? null : RemotePhase.Authentication);

    // Makes a connection of the stream, which it owns from here on, also when it throws. It returns when both sides have their
    // first keys and the host key is accepted; from then on neither the deadline nor the caller's token ends the connection. When
    // it throws, the stream is closed and the loops have ended.
    public static async Task<SshTransport> ConnectAsync(Stream stream, SshTransportOptions options, RemoteDeadline deadline)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(deadline);
        deadline.Enter(RemotePhase.Identification, options.Endpoint);
        RemoteDiagnostics.Report(options.Progress, RemotePhase.Identification, options.Endpoint);
        TransportLog.Identifying(options.Logger, options.Endpoint);
        SshTransport transport = Start(stream, options, deadline);
        try
        {
            using (deadline.Token.UnsafeRegister(static state => ((SshTransport)state!).OnDeadline(), transport))
            {
                transport._info = await transport.Handshake.RunAsync(deadline).ConfigureAwait(false);
            }

            transport.LeaveConnect();
        }
        catch (Exception e)
        {
            // What comes out is what ended the connection first: this exception, unless something else came before it.
            transport.End(e as RemoteException ?? transport.Lost("The host key verifier failed.", isTransient: false, e), e);
            await transport._closing.ConfigureAwait(false);
            ExceptionDispatchInfo.Throw(transport._failure ?? e);
        }

        TransportLog.Connected(options.Logger, options.Endpoint, transport.Info);
        TransportLog.UsesOldAlgorithms(options.Logger, options.Endpoint, transport.Info);
        return transport;
    }

    public void Attach(ISshPacketHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            if (!_isClosed)
            {
                _handler = handler;
                _signal.Set();
                return;
            }
        }

        // The close is over and has told the handler of that time.
        handler.OnClosed(_cause);
    }

    public void RequestSend() => _signal.Set();

    public void Abort(RemoteException cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        End(cause, cause);
    }

    // Asks for new keys. The exchange starts as soon as the user is logged in and no other one is under way.
    public void RequestRekey()
    {
        lock (_gate)
        {
            _rekeyWanted = true;
        }

        StartWantedExchange();
    }

    // Closes the connection in order. It never throws, and every call returns when the connection has ended.
    public async ValueTask DisposeAsync()
    {
        End(null, null);
        await _closing.ConfigureAwait(false);
    }

    // The connect has come to another phase. The receive loop calls this as well.
    internal void Enter(RemotePhase phase)
    {
        _deadline?.Enter(phase, Endpoint);
        RemoteDiagnostics.Report(_options.Progress, phase, Endpoint);
    }

    internal void ThrowIfEnded()
    {
        if (_hasEnded)
        {
            ExceptionDispatchInfo.Throw(_failure!);
        }
    }

    // An exception that left the handler, or anything else on a loop. One that is not ours is a mistake somewhere, for which a
    // peer must not find the connection stuck.
    internal void Fail(Exception error)
    {
        RemoteException cause =
            error as RemoteException
            ?? new RemoteProtocolException(
                $"The connection to {Endpoint} was ended by an unexpected {error.GetType().Name}.",
                Endpoint,
                error
            );
        End(cause, cause);
    }

    // The peer said goodbye, or its stream has ended: nobody is left who could read a DISCONNECT.
    internal void EndByPeer(RemoteConnectionException cause) => End(cause, cause, isPeersEnd: true);

    // This side's KEXINIT of the first exchange, which the connect has made. The receive loop gets it before it can leave: a
    // server that shares nothing with it closes at once, and then the loop has to know both offers to say so.
    internal void StartFirstExchange(KexInit offer)
    {
        lock (_gate)
        {
            _ownOffer = offer;
            if (!_hasEnded)
            {
                _outbox.Enqueue(offer.Payload);
            }

            Handshake.Offered.TrySetResult(offer);
        }

        _signal.Set();
    }

    // The peer has sent the KEXINIT of a later exchange. Returns this side's: the one that is out already when both started at
    // once, else a new one.
    internal KexInit AnswerExchange()
    {
        KexInit offer;
        bool hasStarted;
        lock (_gate)
        {
            if (_peerKeysTaken)
            {
                throw new RemoteProtocolException(
                    "The server started another key exchange before the one under way was over.",
                    Endpoint
                );
            }

            hasStarted = _ownOffer is null;
            offer = _ownOffer ?? StartExchange();
        }

        if (hasStarted)
        {
            TransportLog.Rekeying(Logger, Endpoint);
            _signal.Set();
        }

        return offer;
    }

    // Sends a message of the exchange under way.
    internal void SendInExchange(ReadOnlyMemory<byte> payload) => SendInExchange(payload, null);

    // Sends NEWKEYS, behind which everything is sealed by this cipher.
    internal void SendNewKeys(PacketCipher keys) => SendInExchange(NewKeysMessage, keys);

    // The peer's NEWKEYS has passed.
    internal void OnPeerKeys()
    {
        bool isOver;
        lock (_gate)
        {
            HasPeerKeys = true;
            _peerKeysTaken = true;
            isOver = TryFinishExchange();
        }

        if (isOver)
        {
            OnExchangeOver();
        }
    }

    // Each loop calls this behind every packet of its direction, with what the keys of that direction have carried.
    internal void ReplaceWornKeys(long packets, long bytes)
    {
        if (!AreWorn(packets, bytes, _options.RekeyAfterBytes))
        {
            return;
        }

        lock (_gate)
        {
            // The exchange under way replaces these very keys.
            if (!_isAuthenticated || _ownOffer is not null)
            {
                return;
            }

            _rekeyWanted = true;
        }

        StartWantedExchange();
    }

    internal static bool AreWorn(long packets, long bytes, long rekeyAfterBytes) =>
        packets >= MaxPacketsPerKey || bytes >= rekeyAfterBytes;

    // The handler has taken USERAUTH_SUCCESS. Before it a server ends a connection that asks for new keys (OpenSSH) or that sends
    // a global request (RFC 4252 section 6), so both start here.
    internal void OnAuthenticated()
    {
        lock (_gate)
        {
            if (_isAuthenticated || _hasEnded)
            {
                return;
            }

            _isAuthenticated = true;
            if (_options.KeepAliveInterval > TimeSpan.Zero)
            {
                _keepAliveTimer.Change(_options.KeepAliveInterval, Timeout.InfiniteTimeSpan);
            }
        }

        StartWantedExchange();
    }

    internal void OweUnimplemented(uint sequenceNumber)
    {
        lock (_gate)
        {
            if (!_hasEnded)
            {
                _outbox.OweUnimplemented(sequenceNumber);
            }
        }

        _signal.Set();
    }

    // As in OpenSSH, a PING has an answer only after the login and outside a key exchange.
    internal void OwePong(ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            if (!_hasEnded && _isAuthenticated && _ownOffer is null)
            {
                _outbox.OwePong(data);
            }
        }

        _signal.Set();
    }

    // Takes the oldest request that waits, for a REQUEST_SUCCESS or a REQUEST_FAILURE.
    internal bool TryTakeAnswer(out bool isOwn)
    {
        lock (_gate)
        {
            return _requests.TryAnswer(out isOwn);
        }
    }

    // Takes the request that was the packet with this number, for an UNIMPLEMENTED.
    internal bool TryTakeRefusal(uint sequenceNumber, out bool isOwn)
    {
        lock (_gate)
        {
            return _requests.TryRefuse(sequenceNumber, out isOwn);
        }
    }

    // For the send loop: writes the next payload and returns its length, 0 when nothing waits or may leave. The transport's own
    // come first. With NEWKEYS comes the cipher of the packet behind it. The number is that of the packet it will stand in.
    internal int NextPayload(Span<byte> payload, uint sequenceNumber, out PacketCipher? keys)
    {
        ISshPacketHandler? handler = null;
        bool isOver = false;
        int length;
        lock (_gate)
        {
            length = _outbox.Take(payload, out keys);
            if (keys is not null)
            {
                _ownKeysSent = true;
                isOver = TryFinishExchange();
            }
            else if (length > 0 && payload[0] == SshMessage.GlobalRequest)
            {
                _requests.Note(sequenceNumber, isOwn: true);
            }
            else if (length == 0 && !_hasEnded && !_outbox.IsExchanging)
            {
                handler = _handler;
            }
        }

        if (isOver)
        {
            OnExchangeOver();
        }

        if (handler is null)
        {
            return length;
        }

        length = handler.TakePacket(payload);
        if (length > 0 && WantsReply(payload[..length]))
        {
            lock (_gate)
            {
                _requests.Note(sequenceNumber, isOwn: false);
            }
        }

        return length;
    }

    // GLOBAL_REQUEST is string name, boolean want reply, and what the name asks for (RFC 4254 section 4).
    private static bool WantsReply(ReadOnlySpan<byte> payload)
    {
        if (payload[0] != SshMessage.GlobalRequest)
        {
            return false;
        }

        var reader = new WireReader(payload[1..], "The GLOBAL_REQUEST");
        _ = reader.ReadString();
        return reader.ReadBoolean();
    }

    private static SshTransport Start(Stream stream, SshTransportOptions options, RemoteDeadline deadline)
    {
        // The loops and the timers outlive the connect, so they do not carry the async locals of its caller along.
        bool flows = !ExecutionContext.IsFlowSuppressed();
        if (flows)
        {
            ExecutionContext.SuppressFlow();
        }

        try
        {
            var transport = new SshTransport(stream, options, deadline);
            transport._sending = Task.Run(transport.SendAsync);
            transport._receiving = Task.Run(transport.ReceiveAsync);
            transport._closing = transport.CloseAsync();
            return transport;
        }
        finally
        {
            if (flows)
            {
                ExecutionContext.RestoreFlow();
            }
        }
    }

    private ITimer CreateTimer(TimerCallback callback) =>
        Time.CreateTimer(callback, this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    // The caller's token was cancelled, or the time of the connect is up.
    private void OnDeadline()
    {
        RemoteDeadline deadline = _deadline!;
        Exception failure = deadline.Translate(new OperationCanceledException(deadline.Token));
        End(failure as RemoteException ?? Lost("The connect was cancelled.", isTransient: true, failure), failure);
    }

    // The connect has succeeded, unless the connection has ended by now.
    private void LeaveConnect()
    {
        lock (_gate)
        {
            if (!_hasEnded)
            {
                _deadline = null;
                return;
            }
        }

        ThrowIfEnded();
    }

    private RemoteConnectionException Lost(string message, bool isTransient, Exception innerException) =>
        new(message, isTransient, Endpoint, innerException) { Phase = Phase };

    // A stream fails in the words of its system. The code is the same everywhere, and in one language.
    private RemoteConnectionException Broken(string doing, Exception error)
    {
        SocketException? socketError = error as SocketException ?? error.InnerException as SocketException;
        string reason = socketError?.SocketErrorCode.ToString() ?? error.GetType().Name;
        return Lost($"The connection to {Endpoint} broke while {doing}: {reason}.", isTransient: true, error);
    }

    private async Task ReceiveAsync()
    {
        using SshTransportReceiver receiver = _receiver;
        Task<int>? pending = null;
        try
        {
            while (true)
            {
                int needed = receiver.Open();
                if (_hasEnded)
                {
                    return;
                }

                if (receiver.Awaited is { } answer)
                {
                    // The connect is asking the application. Reading goes on, to notice a server that hangs up, until the buffer
                    // is full; nothing is opened, and the buffer does not grow, so a server that sends without end gains nothing.
                    // The read that is pending when the answer comes is then the next one.
                    if (pending is null)
                    {
                        Memory<byte> room = receiver.MakeRoom(0);
                        pending = room.IsEmpty ? null : ReadAheadAsync(room);
                    }

                    Task[] events = pending is null ? [answer, _ending.Task] : [pending, answer, _ending.Task];
                    await Task.WhenAny(events).ConfigureAwait(false);

                    // The answer goes first when both are there. The read may have found the end, and what has arrived before it
                    // says more than that.
                    if (answer.IsCompleted || pending is not { IsCompleted: true })
                    {
                        continue;
                    }
                }

                int read;
                try
                {
                    if (pending is null)
                    {
                        ValueTask<int> reading = _stream.ReadAsync(receiver.MakeRoom(needed), CancellationToken.None);
                        SpeedCounters.Reads++;
                        SpeedCounters.ReadsAtOnce += reading.IsCompleted ? 1 : 0;
                        read = await reading.ConfigureAwait(false);
                        SpeedCounters.ReadBytes += read;
                    }
                    else
                    {
                        read = await pending.ConfigureAwait(false);
                    }
                }
                catch (Exception e) when (e is not RemoteException)
                {
                    pending = null;
                    throw Broken("reading", e);
                }

                pending = null;
                if (read == 0)
                {
                    EndByPeer(receiver.EndOfStream());
                    return;
                }

                receiver.Advance(read);
                Volatile.Write(ref _lastReceived, Time.GetTimestamp());
                Volatile.Write(ref _silentIntervals, 0);
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            // It may still write into the buffer. The stream is being disposed, which ends it.
            if (pending is not null)
            {
                await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    // Its own method, so that a stream that throws at once makes a failed read of it like any other.
    private async Task<int> ReadAheadAsync(Memory<byte> room) =>
        await _stream.ReadAsync(room, CancellationToken.None).ConfigureAwait(false);

    private async Task SendAsync()
    {
        using SshTransportSender sender = _sender;
        try
        {
            if (_hasEnded)
            {
                return;
            }

            int length = sender.WriteIdentification();
            while (true)
            {
                if (length > 0)
                {
                    try
                    {
                        long writing = System.Diagnostics.Stopwatch.GetTimestamp();
                        await _stream.WriteAsync(sender.Output(length), CancellationToken.None).ConfigureAwait(false);
                        await _stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                        SpeedCounters.WriteTicks += System.Diagnostics.Stopwatch.GetTimestamp() - writing;
                        SpeedCounters.WrittenBytes += length;
                    }
                    catch (Exception e)
                    {
                        // A write that fails says little. What the server said before it closed may still arrive, so the receive
                        // loop has the first word, for a while.
                        await _ending.Task.WaitAsync(Grace, Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        RemoteException cause = e as RemoteException ?? Broken("writing", e);
                        End(cause, cause);
                        return;
                    }
                }

                // Read before the round: what End has left to send is then in this round, or the signal is set for another one.
                bool hasEnded = _hasEnded;
                long filling = System.Diagnostics.Stopwatch.GetTimestamp();
                length = sender.Fill();
                SpeedCounters.FillTicks += System.Diagnostics.Stopwatch.GetTimestamp() - filling;
                SpeedCounters.Fills++;
                if (length == 0)
                {
                    if (hasEnded)
                    {
                        return;
                    }

                    await _signal.WaitAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    // Decides that the connection ends, and how. The first call counts, every other one does nothing. It may be made from
    // anywhere, under a lock of the handler too, so it only stores and wakes.
    private void End(RemoteException? cause, Exception? failure, bool isPeersEnd = false)
    {
        int? disconnectCode = cause switch
        {
            _ when isPeersEnd => null,
            RemoteProtocolException breach => breach.CodeToSend,
            RemoteHostKeyException => HostKeyNotVerifiable,
            _ => ByApplication,
        };
        lock (_gate)
        {
            if (_hasEnded)
            {
                return;
            }

            _cause = cause;
            _failure = failure;
            _outbox.Close(disconnectCode);
            _hasEnded = true;
        }

        _signal.Set();
        _ending.TrySetResult();
    }

    // Carries out the end once it is decided. The peer of a breach or a timeout may be one that does not read, so nothing here
    // waits without a limit. A loop whose stream does not end its call is left behind, and with it its buffer, which that call
    // may still use, and its cipher.
    private async Task CloseAsync()
    {
        await _ending.Task.ConfigureAwait(false);
        _keyAgeTimer.Dispose();
        _rekeyTimer.Dispose();
        _keepAliveTimer.Dispose();

        // The write under way, and the DISCONNECT behind it.
        await _sending.WaitAsync(Grace, Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.WhenAll(Task.Run(DisposeStreamAsync), _sending, _receiving)
            .WaitAsync(Grace, Time)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        ISshPacketHandler? handler;
        lock (_gate)
        {
            _isClosed = true;
            handler = _handler;
        }

        try
        {
            handler?.OnClosed(_cause);
        }
        catch (Exception)
        {
            // Closed completes whatever a handler does.
        }

        TransportLog.Closed(Logger, Endpoint, _cause);
        if (_cause is null)
        {
            _closed.SetResult();
        }
        else
        {
            _closed.SetException(_cause);

            // Perhaps nobody waits for it, and then it is no unobserved exception.
            _ = _closed.Task.Exception;
        }
    }

    // On the pool, for a stream may block the thread that disposes it. Not Dispose: a route with a connection of its own ends
    // that one with its stream.
    private async Task DisposeStreamAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The connection is over, and why is known.
        }
    }

    private void SendInExchange(ReadOnlyMemory<byte> payload, PacketCipher? keys)
    {
        lock (_gate)
        {
            if (_hasEnded)
            {
                keys?.Dispose();
                return;
            }

            _outbox.Enqueue(payload, keys);
        }

        _signal.Set();
    }

    // Starts the exchange that is wanted, if one may start now.
    private void StartWantedExchange()
    {
        lock (_gate)
        {
            if (!_rekeyWanted || !_isAuthenticated || _ownOffer is not null || _hasEnded)
            {
                return;
            }

            StartExchange();
        }

        TransportLog.Rekeying(Logger, Endpoint);
        _signal.Set();
    }

    // Under the lock, outside an exchange. The time runs from here and not from the KEXINIT on the wire, because one that a peer
    // does not read may never leave.
    private KexInit StartExchange()
    {
        _rekeyWanted = false;
        _ownOffer = KexInit.Create(_rekeyOffer!);
        if (!_hasEnded)
        {
            _outbox.Enqueue(_ownOffer.Payload);
            _rekeyDueAt = Time.GetTimestamp();
            _rekeyTimer.Change(_options.RekeyTimeout, Timeout.InfiniteTimeSpan);
        }

        return _ownOffer;
    }

    // Under the lock, by the loop whose NEWKEYS has just passed. True when it was the second of the two.
    private bool TryFinishExchange()
    {
        if (!_ownKeysSent || !_peerKeysTaken || _ownOffer is null || _hasEnded)
        {
            return false;
        }

        _rekeyOffer ??= _ownOffer.Lists.ForRekey();
        _ownOffer = null;
        _ownKeysSent = false;
        _peerKeysTaken = false;
        _rekeyTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _keyAgeTimer.Change(_options.RekeyAfter, Timeout.InfiniteTimeSpan);
        return true;
    }

    private void OnExchangeOver()
    {
        TransportLog.KeysChanged(Logger, Endpoint);
        Handshake.Connected.TrySetResult();
        StartWantedExchange();
    }

    private void OnKeyAge()
    {
        lock (_gate)
        {
            // The exchange under way sets the age back.
            if (_ownOffer is not null)
            {
                return;
            }

            _rekeyWanted = true;
        }

        StartWantedExchange();
    }

    private void OnRekeyTimeout()
    {
        lock (_gate)
        {
            if (_ownOffer is null || _hasEnded)
            {
                return;
            }

            // The call may be early, or late and meant for an exchange that is over.
            TimeSpan left = _options.RekeyTimeout - Time.GetElapsedTime(_rekeyDueAt);
            if (left > TimeSpan.Zero)
            {
                _rekeyTimer.Change(left, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        string message = string.Create(
            CultureInfo.InvariantCulture,
            $"Timed out after {_options.RekeyTimeout.TotalSeconds:0.###} s in phase {RemotePhase.Rekeying}"
                + $" of the connection to {Endpoint}."
        );
        var cause = new RemoteTimeoutException(message, Endpoint) { Phase = RemotePhase.Rekeying };
        End(cause, cause);
    }

    // One interval after the last bytes the server is asked whether it is still there, and every further interval without any
    // counts. That is so whether or not the question could be sent, for a peer that does not read keeps it from leaving.
    private void OnKeepAlive()
    {
        TimeSpan interval = _options.KeepAliveInterval;
        int unanswered;
        bool isOver;
        lock (_gate)
        {
            if (_hasEnded)
            {
                return;
            }

            // An exchange has a limit of its own.
            TimeSpan silence = Time.GetElapsedTime(Volatile.Read(ref _lastReceived));
            if (_ownOffer is not null || silence < interval)
            {
                _keepAliveTimer.Change(_ownOffer is null ? interval - silence : interval, Timeout.InfiniteTimeSpan);
                return;
            }

            // The first silent interval only asks.
            unanswered = Interlocked.Increment(ref _silentIntervals) - 1;
            isOver = unanswered >= _options.KeepAliveMaxUnanswered;
            if (!isOver)
            {
                _outbox.AskKeepAlive();
                _keepAliveTimer.Change(interval, Timeout.InfiniteTimeSpan);
            }
        }

        if (unanswered > 0)
        {
            TransportLog.Unanswered(Logger, Endpoint, unanswered);
        }

        if (!isOver)
        {
            _signal.Set();
            return;
        }

        string message = string.Create(
            CultureInfo.InvariantCulture,
            $"Timed out in phase {RemotePhase.KeepAlive} of the connection to {Endpoint}: {unanswered} intervals of"
                + $" {interval.TotalSeconds:0.###} s in a row brought no answer."
        );
        var cause = new RemoteTimeoutException(message, Endpoint) { Phase = RemotePhase.KeepAlive };
        End(cause, cause);
    }
}
