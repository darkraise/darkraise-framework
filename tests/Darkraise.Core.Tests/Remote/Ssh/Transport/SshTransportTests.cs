using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// A connection that goes well, and what the other tests of the transport have in common.
public sealed class SshTransportTests
{
    private readonly ManualClock _clock = new();

    [Fact(Timeout = 30_000)]
    public async Task The_first_exchange_settles_who_the_server_is_and_what_is_used()
    {
        var verifier = new TransportVerifier();
        await using var run = new TransportRun(_clock) { Verifier = verifier };

        SshTransport transport = await run.ConnectAsync();

        Assert.Equal("SSH-2.0-Peer_1.0", transport.Info.ServerIdentification);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, transport.Info.HostKey);
        Assert.True(transport.Info.StrictKeyExchange);
        Assert.Equal(SshKeyExchangeAlgorithm.Curve25519Sha256, transport.Info.Agreement.KeyExchange);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, transport.Info.Agreement.HostKey);
        Assert.Equal(SshCipherAlgorithm.Aes256Gcm, transport.Info.Agreement.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Gcm, transport.Info.Agreement.CipherToClient);
        Assert.Null(transport.Info.Agreement.MacToServer);
        Assert.Equal(32, transport.SessionId.Length);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey.Blob.ToArray(), transport.HostKeyBlob.ToArray());
        Assert.True(
            PeerKeys.Ed25519Host.PublicKey.Verify(
                SshSignatureAlgorithm.Ed25519,
                transport.SessionId.Span,
                transport.HostKeySignature.Span
            )
        );
        Assert.Equal(TransportRun.Endpoint, transport.Endpoint);
        Assert.Equal(32_777, transport.MaxPayloadLength);
        Assert.Same(SshServerExtensions.None, transport.Extensions);
        Assert.False(transport.Closed.IsCompleted);

        // Both questions are asked once, about the host by the name it was given.
        Assert.Equal([TransportRun.Endpoint], verifier.KeyTypesAskedFor);
        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(TransportRun.Endpoint, asked.Endpoint);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, asked.Key);
        Assert.Equal([RemotePhase.Identification, RemotePhase.KeyExchange, RemotePhase.HostKeyVerification], run.Progress.Phases);
        await run.EndAsync();
    }

    // Each key exchange, host key type, cipher and MAC that SshAlgorithms.Modern has, once: a login goes through both ways under
    // the first keys, and a request under the second ones. The key exchanges with SHA-384 and SHA-512 have a longer session id.
    // What SshAlgorithms.Legacy has beyond that is in LegacyConnectionTests.
    [Fact(Timeout = 60_000)]
    public async Task Both_sides_have_the_same_keys_with_every_algorithm()
    {
        (SshPrivateKey Key, SshAlgorithms Algorithms)[] rows =
        [
            (
                PeerKeys.Ed25519Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.MLKem768X25519Sha256],
                    HostKeys = [SshSignatureAlgorithm.Ed25519],
                    Ciphers = [SshCipherAlgorithm.Aes256Gcm],
                }
            ),
            (
                PeerKeys.EcdsaP256Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.Curve25519Sha256],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP256],
                    Ciphers = [SshCipherAlgorithm.Aes128Gcm],
                }
            ),
            (
                PeerKeys.EcdsaP384Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP384],
                    Ciphers = [SshCipherAlgorithm.ChaCha20Poly1305],
                }
            ),
            (
                PeerKeys.EcdsaP521Host,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP256],
                    HostKeys = [SshSignatureAlgorithm.EcdsaNistP521],
                    Ciphers = [SshCipherAlgorithm.Aes256Ctr],
                    Macs = [SshMacAlgorithm.HmacSha512Etm],
                }
            ),
            (
                PeerKeys.RsaHost,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP384],
                    HostKeys = [SshSignatureAlgorithm.RsaSha512],
                    Ciphers = [SshCipherAlgorithm.Aes128Ctr],
                    Macs = [SshMacAlgorithm.HmacSha256Etm],
                }
            ),
            (
                PeerKeys.RsaHost,
                new SshAlgorithms
                {
                    KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP521],
                    HostKeys = [SshSignatureAlgorithm.RsaSha256],
                    Ciphers = [SshCipherAlgorithm.Aes256Gcm],
                }
            ),
        ];

        // An agent is shown the first exchange (session-bind@openssh.com), which has to hold with each of them and after the
        // second one too.
        List<string> failures = [];
        foreach ((SshPrivateKey key, SshAlgorithms algorithms) in rows)
        {
            await using var run = new TransportRun(_clock, new SshServerPeerOptions { Time = _clock, HostKeys = [key] })
            {
                Algorithms = algorithms,
            };
            Exception? error = await Record.ExceptionAsync(async () =>
            {
                await run.LogInAsync();
                await run.RoundTripAsync();
                await run.Peer.RekeyAsync().WaitAsync(TestContext.Current.CancellationToken);
                await run.RoundTripAsync();
                await run.EndAsync();
                Assert.Equal(algorithms.KeyExchanges[0], run.Transport.Info.Agreement.KeyExchange);
                Assert.Equal(algorithms.HostKeys[0], run.Transport.Info.Agreement.HostKey);
                SshPublicKey shown = SshPublicKey.FromBlob(run.Transport.HostKeyBlob.Span);
                Assert.Equal(key.PublicKey, shown);
                Assert.True(
                    shown.Verify(algorithms.HostKeys[0], run.Transport.SessionId.Span, run.Transport.HostKeySignature.Span),
                    "The signature does not hold over the session id."
                );
            });
            if (error is not null)
            {
                failures.Add($"{algorithms.KeyExchanges[0]}: {error}");
            }
        }

        Assert.Empty(failures);
    }

    // A read may end anywhere: within a line, within the length of a packet, in front of its tag.
    [Theory(Timeout = 30_000)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr)]
    public async Task Reads_of_a_single_byte_make_the_same_connection(SshCipherAlgorithm cipher)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            LinesBefore = ["Authorized use only.", ""],
            SignatureAlgorithms = ["ssh-ed25519"],
        };
        await using var run = new TransportRun(_clock, server) { Algorithms = TransportRun.Policy with { Ciphers = [cipher] } };
        run.Wire.ReadsSingleBytes = true;

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(TestContext.Current.CancellationToken);
        await run.RoundTripAsync();

        Assert.Equal("SSH-2.0-Peer_1.0", run.Transport.Info.ServerIdentification);
        Assert.Equal(["ssh-ed25519"], run.Transport.Extensions.SignatureAlgorithms!.AsEnumerable());
        await run.EndAsync();
    }

    // What the deadline and the caller could still do to a connect must not reach the connection it has made.
    [Fact(Timeout = 30_000)]
    public async Task Once_connected_neither_the_deadline_nor_the_caller_ends_the_connection()
    {
        using var caller = new CancellationTokenSource();
        await using var run = new TransportRun(_clock);
        using var deadline = new RemoteDeadline(
            TransportRun.ConnectTimeout,
            RemotePhase.Connecting,
            TransportRun.Endpoint,
            _clock,
            caller.Token
        );
        await run.ConnectAsync(deadline);

        _clock.Advance(TransportRun.ConnectTimeout);
        Assert.True(deadline.IsExpired);
        await caller.CancelAsync();

        await run.LogInAsync();
        await run.RoundTripAsync();
        await run.EndAsync();
    }
}

// A transport of the module, the scripted server at its other end, and a clock that the test moves.
internal sealed class TransportRun : IAsyncDisposable
{
    public static readonly RemoteEndpoint Endpoint = new("peer.test", 22);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    // A route that leads through a proxy leaves the deadline with the proxy's name in it.
    private static readonly RemoteEndpoint Proxy = new("proxy.test", 1080);

    private readonly ManualClock _clock;
    private readonly CancellationTokenRegistration _timeUp;
    private bool _isServing;
    private SshTransport? _transport;
    private TransportHandler? _handler;

    public TransportRun(ManualClock clock, SshServerPeerOptions? server = null)
    {
        _clock = clock;
        Peer = new SshServerPeer(server ?? new SshServerPeerOptions { Time = clock });
        Wire = new WatchedStream(Peer.Wire.First);

        // Ends whatever a test waits for when its time is up: a body that goes on behind that ends the run of all the others.
        _timeUp = Token.Register(() =>
        {
            Peer.Cut();
            Wire.GoOnWriting();
        });
    }

    // The same on every processor, and quick.
    public static SshAlgorithms Policy { get; } =
        new()
        {
            KeyExchanges = [SshKeyExchangeAlgorithm.Curve25519Sha256, SshKeyExchangeAlgorithm.EcdhNistP256],
            Ciphers = [SshCipherAlgorithm.Aes256Gcm, SshCipherAlgorithm.ChaCha20Poly1305, SshCipherAlgorithm.Aes256Ctr],
        };

    public SshServerPeer Peer { get; }

    // The client's end of the wire to Peer.
    public WatchedStream Wire { get; }

    public TransportProgress Progress { get; } = new();

    public IHostKeyVerifier Verifier { get; init; } = new TransportVerifier();

    public SshAlgorithms Algorithms { get; init; } = Policy;

    public RemoteLimits Limits { get; init; } = RemoteLimits.Default;

    // Nothing happens by itself unless a test asks for it.
    public long RekeyAfterBytes { get; init; } = long.MaxValue;

    public TimeSpan RekeyAfter { get; init; } = Timeout.InfiniteTimeSpan;

    public TimeSpan RekeyTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan KeepAliveInterval { get; init; }

    public int KeepAliveMaxUnanswered { get; init; } = 3;

    public ISimpleLogger? Logger { get; init; }

    // The test's own, unless a caller gives up.
    public CancellationToken Caller { get; init; } = Token;

    public SshTransport Transport => _transport ?? throw new InvalidOperationException("There is no connection.");

    public TransportHandler Handler => _handler ?? throw new InvalidOperationException("Nobody has logged in.");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Waits for what another thread is about to do.
    public static async Task UntilAsync(Func<bool> condition)
    {
        for (int turn = 0; !condition(); turn++)
        {
            if (turn < 200)
            {
                Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            else
            {
                await Task.Delay(1, Token);
            }
        }
    }

    // Connects to Peer.
    public Task<SshTransport> ConnectAsync() => ConnectAsync(Wire);

    // Connects to whoever is at the other end of the stream, which is Peer without anybody watching for Peer.Wire.First.
    public async Task<SshTransport> ConnectAsync(Stream stream)
    {
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.ProxyHandshake, Proxy, _clock, Caller);
        return await ConnectAsync(stream, deadline);
    }

    public Task<SshTransport> ConnectAsync(RemoteDeadline deadline) => ConnectAsync(Wire, deadline);

    // Connects and logs in by password, as the layer above does.
    public async Task<TransportHandler> LogInAsync()
    {
        TransportHandler handler = await AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
        return handler;
    }

    // Connects, unless that was done, and attaches the handler.
    public async Task<TransportHandler> AttachAsync()
    {
        SshTransport transport = _transport ?? await ConnectAsync();
        _handler = new TransportHandler(transport);
        transport.Attach(_handler);
        return _handler;
    }

    // Opens a channel on which the scripted server sends back what it gets, and returns the server's number for it.
    public async Task<uint> OpenEchoAsync()
    {
        Handler.Send(TransportMessage.OpenSession);
        byte[] confirmation = await Handler.ReceiveAsync(SshMessage.ChannelOpenConfirmation);
        uint channel = BinaryPrimitives.ReadUInt32BigEndian(confirmation.AsSpan(5));
        Handler.Send(TransportMessage.Shell(channel));
        return channel;
    }

    // Sends a request and waits for its answer, so that whatever either side sent before has arrived.
    public async Task RoundTripAsync()
    {
        Handler.Send(TransportMessage.GlobalRequest("round-trip@peer.test", wantsReply: true));
        await Handler.ReceiveAsync(SshMessage.RequestSuccess);
    }

    // Leaves the send loop with a write that does not end, as before a server that does not read.
    public async Task StopWritingAsync()
    {
        Wire.HoldWrites();
        Handler.Send(TransportMessage.GlobalRequest("stuck@peer.test", wantsReply: false));
        await UntilAsync(() => Wire.IsHolding);
    }

    // The reason of the DISCONNECT, which was the last thing that this side sent, and that it sent before it had keys.
    public uint GoodbyeInTheClear() => TransportMessage.DisconnectCode(TransportMessage.InTheClear(Wire.Written)[^1]);

    // Closes the connection from this side. The server must have found nothing wrong with anything it was sent.
    public async Task EndAsync()
    {
        await Transport.DisposeAsync();
        await Peer.Completion.WaitAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _timeUp.DisposeAsync();
        await Peer.DisposeAsync();
        if (_transport is not null)
        {
            Task closing = _transport.DisposeAsync().AsTask();

            // A test that failed may leave a write that is held, for which the close waits on the clock.
            Wire.GoOnWriting();
            await closing;
        }
    }

    private async Task<SshTransport> ConnectAsync(Stream stream, RemoteDeadline deadline)
    {
        if (!_isServing && (stream == Wire || stream == Peer.Wire.First))
        {
            _isServing = true;
            await Peer.Route.OpenAsync(new ConnectionRequest(Endpoint), CancellationToken.None);
        }

        var options = new SshTransportOptions
        {
            Endpoint = Endpoint,
            HostKeyVerifier = Verifier,
            Algorithms = Algorithms,
            Limits = Limits,
            RekeyAfterBytes = RekeyAfterBytes,
            RekeyAfter = RekeyAfter,
            RekeyTimeout = RekeyTimeout,
            KeepAliveInterval = KeepAliveInterval,
            KeepAliveMaxUnanswered = KeepAliveMaxUnanswered,
            Logger = Logger,
            Progress = Progress,
            Time = _clock,
        };
        _transport = await SshTransport.ConnectAsync(stream, options, deadline);
        return _transport;
    }
}

// The layer above, which a test plays: it sends what it is told to and keeps what it gets.
internal sealed class TransportHandler(ISshPacketLink link) : ISshPacketHandler
{
    private readonly ConcurrentQueue<byte[]> _outgoing = new();
    private readonly Channel<byte[]> _received = Channel.CreateUnbounded<byte[]>();
    private readonly TaskCompletionSource<RemoteException?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _callsUnderWay;
    private int _closings;

    // Which numbers this layer knows.
    public Func<byte, bool> Knows { get; set; } = static number => number is 6 or (>= 50 and <= 61) or (>= 80 and <= 100);

    // Runs inside OnPacket, TakePacket and OnClosed, where a test wants something to happen.
    public Action<byte[]>? Receiving { get; set; }

    public Action? Taking { get; set; }

    public Action? Closing { get; set; }

    // The cause that OnClosed was called with.
    public Task<RemoteException?> Closed => _closed.Task;

    public int Closings => Volatile.Read(ref _closings);

    // OnClosed came while another method was still running, or a method ran behind it.
    public bool WasCalledOutOfOrder { get; private set; }

    public bool OnPacket(ReadOnlySpan<byte> payload)
    {
        byte[] copy = payload.ToArray();
        Enter();
        try
        {
            Receiving?.Invoke(copy);
        }
        finally
        {
            Interlocked.Decrement(ref _callsUnderWay);
        }

        _received.Writer.TryWrite(copy);
        return Knows(copy[0]);
    }

    public int TakePacket(Span<byte> destination)
    {
        Enter();
        try
        {
            Taking?.Invoke();
            if (!_outgoing.TryDequeue(out byte[]? payload))
            {
                return 0;
            }

            payload.CopyTo(destination);
            return payload.Length;
        }
        finally
        {
            Interlocked.Decrement(ref _callsUnderWay);
        }
    }

    public void OnClosed(RemoteException? cause)
    {
        Interlocked.Increment(ref _closings);
        if (Volatile.Read(ref _callsUnderWay) != 0)
        {
            WasCalledOutOfOrder = true;
        }

        _received.Writer.TryComplete();
        _closed.TrySetResult(cause);
        Closing?.Invoke();
    }

    public void Send(params ReadOnlySpan<byte[]> payloads)
    {
        foreach (byte[] payload in payloads)
        {
            _outgoing.Enqueue(payload);
        }

        link.RequestSend();
    }

    // Has something to send and does not say so.
    public void Keep(byte[] payload) => _outgoing.Enqueue(payload);

    // The next payload, which has this number.
    public async Task<byte[]> ReceiveAsync(byte number)
    {
        byte[] payload = await ReceiveAsync();
        Assert.Equal(number, payload[0]);
        return payload;
    }

    public async Task<byte[]> ReceiveAsync() => await _received.Reader.ReadAsync(TestContext.Current.CancellationToken);

    private void Enter()
    {
        Interlocked.Increment(ref _callsUnderWay);
        if (Closings != 0)
        {
            WasCalledOutOfOrder = true;
        }
    }
}

internal sealed class TransportVerifier : IHostKeyVerifier
{
    private readonly ConcurrentQueue<HostKeyContext> _asked = new();
    private readonly ConcurrentQueue<RemoteEndpoint> _keyTypesAskedFor = new();

    public Func<HostKeyContext, CancellationToken, ValueTask<HostKeyDecision>> Judge { get; init; } =
        static (_, _) => ValueTask.FromResult(HostKeyDecision.Accept);

    public Func<CancellationToken, ValueTask<IReadOnlyList<string>>> KeyTypes { get; init; } =
        static _ => ValueTask.FromResult<IReadOnlyList<string>>([]);

    public IEnumerable<HostKeyContext> Asked => _asked;

    public IEnumerable<RemoteEndpoint> KeyTypesAskedFor => _keyTypesAskedFor;

    public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        _asked.Enqueue(context);
        return Judge(context, cancellationToken);
    }

    public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken)
    {
        _keyTypesAskedFor.Enqueue(endpoint);
        return KeyTypes(cancellationToken);
    }
}

internal sealed class TransportProgress : IProgress<RemoteProgress>
{
    private readonly ConcurrentQueue<RemoteProgress> _steps = new();

    public IEnumerable<RemotePhase> Phases => _steps.Select(static step => step.Phase);

    public void Report(RemoteProgress value) => _steps.Enqueue(value);
}

internal sealed class TransportLogger(LogLevel lowest) : ISimpleLogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _lines = new();

    public string CategoryName => "Remote.Test";

    // Runs inside each call.
    public Action? Logging { get; init; }

    public string[] LinesAt(LogLevel level) => [.. _lines.Where(line => line.Level == level).Select(static line => line.Message)];

    public bool IsEnabled(LogLevel level) => level >= lowest;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        _lines.Enqueue((level, message));
        Logging?.Invoke();
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
}

// The client's end of a wire, which a test looks into and gets in the way of. Like a route's stream that has a buffer of its own,
// it keeps what is written until it is flushed.
internal sealed class WatchedStream(Stream inner) : Stream
{
    private readonly Lock _gate = new();
    private readonly List<int> _writes = [];
    private readonly HashSet<byte[]> _readBuffers = [];
    private readonly HashSet<byte[]> _writeBuffers = [];
    private readonly MemoryStream _written = new();
    private readonly MemoryStream _unflushed = new();
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile TaskCompletionSource? _held;
    private volatile bool _isHolding;
    private volatile Exception? _writeError;
    private long _bytesRead;
    private int _readsUnderWay;
    private int _writesUnderWay;
    private int _flushes;
    private int _disposals;

    // Its calls go on when it is disposed, as those of a careless route's stream may.
    public bool IgnoresDispose { get; set; }

    // Each read brings one byte, whatever has arrived.
    public bool ReadsSingleBytes { get; set; }

    public long BytesRead => Interlocked.Read(ref _bytesRead);

    public bool IsReading => Volatile.Read(ref _readsUnderWay) != 0;

    public bool IsWriting => Volatile.Read(ref _writesUnderWay) != 0;

    // A write waits since HoldWrites. One from before it may be under way beside that.
    public bool IsHolding => _isHolding;

    // How many buffers its reads were given. It is the same one, unless the reader took a larger one.
    public int ReadBuffers
    {
        get
        {
            lock (_gate)
            {
                return _readBuffers.Count;
            }
        }
    }

    // The arrays that its reads and writes were given.
    public byte[][] Buffers
    {
        get
        {
            lock (_gate)
            {
                return [.. _readBuffers, .. _writeBuffers];
            }
        }
    }

    // The size of each write that was begun.
    public int[] Writes
    {
        get
        {
            lock (_gate)
            {
                return [.. _writes];
            }
        }
    }

    // All that was written.
    public byte[] Written
    {
        get
        {
            lock (_gate)
            {
                return _written.ToArray();
            }
        }
    }

    public int Flushes => Volatile.Read(ref _flushes);

    // How often DisposeAsync was called.
    public int Disposals => Volatile.Read(ref _disposals);

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // The next write waits, as for a peer that does not read.
    public void HoldWrites() => _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void GoOnWriting() => _held?.TrySetResult();

    // Every write from here on fails.
    public void FailWrites(Exception error) => _writeError = error;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Assert.False(cancellationToken.CanBeCanceled);
        Assert.True(MemoryMarshal.TryGetArray<byte>(buffer, out ArraySegment<byte> segment));
        lock (_gate)
        {
            _readBuffers.Add(segment.Array!);
        }

        Interlocked.Increment(ref _readsUnderWay);
        try
        {
            int read = await inner.ReadAsync(ReadsSingleBytes ? buffer[..1] : buffer, cancellationToken);
            Interlocked.Add(ref _bytesRead, read);
            return read;
        }
        finally
        {
            Interlocked.Decrement(ref _readsUnderWay);
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Assert.False(cancellationToken.CanBeCanceled);
        Assert.True(MemoryMarshal.TryGetArray(buffer, out ArraySegment<byte> segment));
        lock (_gate)
        {
            _writeBuffers.Add(segment.Array!);
            _writes.Add(buffer.Length);
            _written.Write(buffer.Span);
        }

        if (_writeError is { } error)
        {
            throw error;
        }

        Interlocked.Increment(ref _writesUnderWay);
        try
        {
            if (_held is { } held)
            {
                _isHolding = true;
                await Task.WhenAny(held.Task, _disposed.Task);
                _isHolding = false;
                ObjectDisposedException.ThrowIf(_disposed.Task.IsCompleted, this);
            }

            lock (_gate)
            {
                _unflushed.Write(buffer.Span);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _writesUnderWay);
        }
    }

    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        Assert.False(cancellationToken.CanBeCanceled);
        Interlocked.Increment(ref _flushes);
        byte[] unflushed;
        lock (_gate)
        {
            unflushed = _unflushed.ToArray();
            _unflushed.SetLength(0);
        }

        Interlocked.Increment(ref _writesUnderWay);
        try
        {
            await inner.WriteAsync(unflushed, cancellationToken);
            await inner.FlushAsync(cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _writesUnderWay);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposals);
        if (!IgnoresDispose)
        {
            _disposed.TrySetResult();
            await inner.DisposeAsync();
        }

        await base.DisposeAsync();
    }

    public override void Flush() => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}

// Payloads that the tests send, and what they read in those they get.
internal static class TransportMessage
{
    public static byte[] ServiceRequest => Text(SshMessage.ServiceRequest, "ssh-userauth");

    // What the scripted server takes.
    public static byte[] Password =>
        Of(
            SshMessage.UserAuthRequest,
            static message =>
            {
                message.WriteText("user");
                message.WriteText("ssh-connection");
                message.WriteText("password");
                message.WriteBoolean(false);
                message.WriteText("password");
            }
        );

    // With the largest window there is, so that nothing has to be given back.
    public static byte[] OpenSession =>
        Of(
            SshMessage.ChannelOpen,
            static message =>
            {
                message.WriteText("session");
                message.WriteUInt32(7);
                message.WriteUInt32(uint.MaxValue);
                message.WriteUInt32(32 * 1024);
            }
        );

    public static byte[] Shell(uint channel) =>
        Of(
            SshMessage.ChannelRequest,
            message =>
            {
                message.WriteUInt32(channel);
                message.WriteText("shell");
                message.WriteBoolean(false);
            }
        );

    public static byte[] ChannelData(uint channel, byte[] data) =>
        Of(
            SshMessage.ChannelData,
            message =>
            {
                message.WriteUInt32(channel);
                message.WriteString(data);
            }
        );

    public static byte[] Of(byte number, Action<WireBuffer>? fields = null)
    {
        using var message = new WireBuffer();
        message.WriteByte(number);
        fields?.Invoke(message);
        return message.Span.ToArray();
    }

    public static byte[] Text(byte number, string text) => Of(number, message => message.WriteText(text));

    // IGNORE, PING and PONG hold one string of any bytes.
    public static byte[] Data(byte number, int length) => Of(number, message => message.WriteString(new byte[length]));

    public static byte[] Number(byte number, uint value) => Of(number, message => message.WriteUInt32(value));

    public static byte[] GlobalRequest(string name, bool wantsReply) =>
        Of(
            SshMessage.GlobalRequest,
            message =>
            {
                message.WriteText(name);
                message.WriteBoolean(wantsReply);
            }
        );

    public static byte[] ExtInfo(string algorithms) =>
        Of(
            SshMessage.ExtInfo,
            message =>
            {
                message.WriteUInt32(1);
                message.WriteText("server-sig-algs");
                message.WriteText(algorithms);
            }
        );

    // The reason code of a DISCONNECT, whose text is always the same and whose language is empty.
    public static uint DisconnectCode(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload, "The DISCONNECT");
        Assert.Equal(SshMessage.Disconnect, reader.ReadByte());
        uint code = reader.ReadUInt32();
        Assert.Equal("The client closed the connection.", reader.ReadText());
        Assert.Equal("", reader.ReadText());
        reader.ExpectEnd();
        return code;
    }

    // The payloads in what a client wrote before it had keys, behind its identification. NEWKEYS is the last of them.
    public static List<byte[]> InTheClear(byte[] written)
    {
        int start = written.AsSpan().IndexOf((byte)'\n') + 1;
        using var opener = new PacketOpener(RemoteLimits.Default);
        List<byte[]> payloads = [];
        while (
            payloads is not [.., [SshMessage.NewKeys]]
            && opener.TryOpen(written.AsSpan(start), out ReadOnlySpan<byte> payload, out int size)
        )
        {
            payloads.Add(payload.ToArray());
            start += size;
        }

        return payloads;
    }
}
