using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The packet seam without cryptography, for the tests of a handler. It keeps the rules that stand at ISshPacketLink: OnPacket
// and TakePacket run on two loops of its own and never inside RequestSend, Attach or Abort, and no lock of its own is held
// during a call. The test is the server: it delivers payloads and receives those of the handler, or lets the link echo.
[Experimental("DRREMOTE001")]
internal sealed class MemoryPacketLink : ISshPacketLink, IAsyncDisposable
{
    // A CHANNEL_DATA of 32 KiB with the 9 bytes in front of it, and the most that any other message may have (RFC 4253
    // section 6.1).
    private const int LongestPayload = 32_777;
    private const int LongestOtherPayload = 32_768;

    private static readonly byte[] FixedSessionId = [.. Enumerable.Range(1, 32).Select(static number => (byte)number)];

    private readonly Lock _gate = new();
    private readonly AsyncSignal _toReceive = new();
    private readonly AsyncSignal _toSend = new();
    private readonly Channel<byte[]> _sent = Channel.CreateUnbounded<byte[]>();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PeerEcho _echo;
    private readonly Task _running;

    // What was delivered and not handed over yet, and packets to use again.
    private readonly Queue<PeerPacket> _delivered = new();
    private readonly Stack<PeerPacket> _free = new();

    private ISshPacketHandler? _handler;

    // The first of End, Abort, DisposeAsync and a loop that fails sets the cause. After End the handler still gets what was
    // delivered before it; when one of the others has come, nothing but OnClosed.
    private RemoteException? _cause;
    private bool _hasCause;
    private bool _isEnding;
    private bool _isClosing;
    private bool _hasClosed;

    private volatile SshServerExtensions _extensions = SshServerExtensions.None;
    private volatile bool _echoes;
    private int _unknown;

    // Set while sends are held; and the thread on which a TakePacket runs, or 0. Each side sets its own field before it looks
    // at the other's.
    private int _holds;
    private int _takingThread;

    public MemoryPacketLink(
        SshAlgorithms? algorithms = null,
        RemoteLimits? limits = null,
        TimeProvider? time = null,
        ISimpleLogger? logger = null
    )
    {
        Algorithms = algorithms ?? SshAlgorithms.Modern;
        Limits = limits ?? RemoteLimits.Default;
        Time = time ?? TimeProvider.System;
        Logger = logger;
        _echo = new PeerEcho(this);
        _running = RunAsync();
    }

    public ReadOnlyMemory<byte> SessionId => FixedSessionId;

    // Empty until a test sets them, because no key exchange has made them. Set them before the handler looks.
    public ReadOnlyMemory<byte> HostKeyBlob { get; set; }

    public ReadOnlyMemory<byte> HostKeySignature { get; set; }

    public IReadOnlyList<string> HostKeyAlgorithms { get; set; } = [];

    public RemoteEndpoint Endpoint { get; } = new("peer.test", 22);

    public RemoteLimits Limits { get; }

    public SshAlgorithms Algorithms { get; }

    public ISimpleLogger? Logger { get; }

    public TimeProvider Time { get; }

    public SshServerExtensions Extensions
    {
        get => _extensions;
        set => _extensions = value;
    }

    public int MaxPayloadLength => LongestPayload;

    public Task Closed => _closed.Task;

    // How often OnPacket returned false. The transport answers those with UNIMPLEMENTED.
    public int Unknown => Volatile.Read(ref _unknown);

    // While it is true no TakePacket is called, as in a key exchange or before a peer that does not read. The setter waits
    // for one that runs, so none runs once it has returned; do not call it under a lock that TakePacket takes. False makes
    // the link ask by itself.
    public bool HoldsSends
    {
        get => Volatile.Read(ref _holds) != 0;
        set
        {
            Interlocked.Exchange(ref _holds, value ? 1 : 0);
            if (value)
            {
                WaitForTake();
            }
            else
            {
                _toSend.Set();
            }
        }
    }

    // While it is true the link is a server that echoes (PeerEcho), and what the handler sends is not kept for ReceiveAsync.
    public bool Echoes
    {
        get => _echoes;
        set => _echoes = value;
    }

    // A payload of the server, for OnPacket. It waits while no handler is attached. On a link that ends it is dropped.
    public void Deliver(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            if (_isEnding || _isClosing)
            {
                return;
            }

            PeerPacket packet = _free.TryPop(out PeerPacket? used) ? used : new PeerPacket();
            packet.Set(payload);
            _delivered.Enqueue(packet);
        }

        _toReceive.Set();
    }

    // The next payload that the handler sends, from the first on. When the link has closed and all of them were received, it
    // throws an EndOfStreamException with the cause inside.
    public async ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _sent.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw new EndOfStreamException("The link has closed and the handler sent nothing more.", _cause);
        }
    }

    // Closes the link as the transport does at the end of its stream: the handler gets what was delivered before, then
    // OnClosed. A null cause is that of a link which this side closed.
    public void End(RemoteException? cause)
    {
        lock (_gate)
        {
            if (!_hasCause)
            {
                _hasCause = true;
                _isEnding = true;
                _cause = cause;
            }
        }

        _toReceive.Set();
    }

    public void Attach(ISshPacketHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        bool isTooLate;
        lock (_gate)
        {
            isTooLate = _hasClosed;
            if (!isTooLate)
            {
                _handler = handler;
            }
        }

        if (isTooLate)
        {
            handler.OnClosed(_cause);
            return;
        }

        _toReceive.Set();
        _toSend.Set();
    }

    public void RequestSend() => _toSend.Set();

    public void Abort(RemoteException cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        Close(cause);
    }

    // Closes the link as this side, unless it is closing, and returns when OnClosed has.
    public async ValueTask DisposeAsync()
    {
        Close(null);
        await _running.ConfigureAwait(false);
    }

    private void Close(RemoteException? cause)
    {
        lock (_gate)
        {
            _isClosing = true;
            if (!_hasCause)
            {
                _hasCause = true;
                _cause = cause;
            }
        }

        _toReceive.Set();
        _toSend.Set();
    }

    private async Task RunAsync()
    {
        await Task.WhenAll(Task.Run(ReceiveLoopAsync), Task.Run(SendLoopAsync)).ConfigureAwait(false);

        // An Attach that comes from here on finds the link closed, so OnClosed goes to one handler, the last.
        ISshPacketHandler? last;
        lock (_gate)
        {
            _hasClosed = true;
            last = _handler;
        }

        try
        {
            last?.OnClosed(_cause);
        }
        catch (Exception e)
        {
            _cause ??= Failure(e);
        }

        _sent.Writer.TryComplete();
        if (_cause is null)
        {
            _closed.SetResult();
        }
        else
        {
            // Nobody may be waiting for it.
            _closed.SetException(_cause);
            _ = _closed.Task.Exception;
        }
    }

    private async Task ReceiveLoopAsync()
    {
        try
        {
            while (!HasNothingToDeliver())
            {
                await _toReceive.WaitAsync().ConfigureAwait(false);
                while (TryTakeDelivered(out PeerPacket? packet, out ISshPacketHandler? handler))
                {
                    if (!handler.OnPacket(packet.Payload))
                    {
                        Interlocked.Increment(ref _unknown);
                    }

                    lock (_gate)
                    {
                        _free.Push(packet);
                    }
                }
            }

            // All that came before an End was handed over, and the other loop ends too.
            Close(null);
        }
        catch (Exception e)
        {
            Close(Failure(e));
        }
    }

    private async Task SendLoopAsync()
    {
        byte[] buffer = new byte[LongestPayload];
        try
        {
            while (true)
            {
                await _toSend.WaitAsync().ConfigureAwait(false);
                while (TryGetHandler(out ISshPacketHandler? handler))
                {
                    int length = Take(handler, buffer);
                    if (length == 0)
                    {
                        break;
                    }

                    Pass(buffer.AsSpan(0, length));
                }

                if (IsClosing())
                {
                    return;
                }
            }
        }
        catch (Exception e)
        {
            Close(Failure(e));
        }
    }

    private int Take(ISshPacketHandler handler, byte[] buffer)
    {
        Interlocked.Exchange(ref _takingThread, Environment.CurrentManagedThreadId);
        try
        {
            return HoldsSends ? 0 : handler.TakePacket(buffer);
        }
        finally
        {
            Volatile.Write(ref _takingThread, 0);
        }
    }

    private void WaitForTake()
    {
        var spin = new SpinWait();
        int taking;
        while ((taking = Volatile.Read(ref _takingThread)) != 0 && taking != Environment.CurrentManagedThreadId)
        {
            spin.SpinOnce();
        }
    }

    private void Pass(ReadOnlySpan<byte> payload)
    {
        if (payload[0] != SshMessage.ChannelData && payload.Length > LongestOtherPayload)
        {
            throw new InvalidOperationException($"The handler sends message {payload[0]} with {payload.Length} bytes.");
        }

        if (_echoes)
        {
            _echo.Take(payload);
        }
        else
        {
            _sent.Writer.TryWrite(payload.ToArray());
        }
    }

    private bool TryTakeDelivered([NotNullWhen(true)] out PeerPacket? packet, [NotNullWhen(true)] out ISshPacketHandler? handler)
    {
        lock (_gate)
        {
            packet = null;
            handler = _handler;
            return !_isClosing && handler is not null && _delivered.TryDequeue(out packet);
        }
    }

    private bool TryGetHandler([NotNullWhen(true)] out ISshPacketHandler? handler)
    {
        lock (_gate)
        {
            handler = _handler;
            return !_isClosing && handler is not null;
        }
    }

    private bool HasNothingToDeliver()
    {
        lock (_gate)
        {
            return _isClosing || (_isEnding && (_handler is null || _delivered.Count == 0));
        }
    }

    private bool IsClosing()
    {
        lock (_gate)
        {
            return _isClosing;
        }
    }

    private RemoteException Failure(Exception error) =>
        error as RemoteException
        ?? new RemoteProtocolException($"A packet handler failed with {error.GetType().Name}.", Endpoint, error);
}
