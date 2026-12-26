using System.Net.Sockets;
using System.Text;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// One scripted SSH server for one connection, in memory or over a socket. It is a correct server first: it keeps the
// protocol, and takes a client that does not for an error, which ends the connection with a DISCONNECT and faults Completion.
// A test scripts it with its options, and moves it on with the methods here, from any thread.
// The threads: one loop receives and answers, and whoever has something to send sends it (SshServerPeerSender). Each program
// runs on the thread pool.
internal sealed class SshServerPeer : IAsyncDisposable
{
    private const int ReceiveBufferSize = 64 * 1024;

    // SSH_DISCONNECT_BY_APPLICATION (RFC 4253 section 11.1).
    private const int ByApplication = 11;

    private readonly SshServerPeerOptions _options;
    private readonly PeerJournal _journal = new();
    private readonly SshServerPeerSender _sender;
    private readonly SshServerPeerExchange _exchange;
    private readonly SshServerPeerLogin _login;
    private readonly SshServerPeerChannels _channels;
    private readonly CancellationTokenSource _ending = new();
    private readonly AsyncSignal _resumed = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Stream? _stream;
    private volatile bool _isPaused;

    // The server's own error, when it did not come up in the receiving loop.
    private Exception? _failure;

    // Set by the client's DISCONNECT, on the receiving loop.
    private bool _hasClientLeft;

    public SshServerPeer(SshServerPeerOptions? options = null)
    {
        _options = options ?? new SshServerPeerOptions();
        _sender = new SshServerPeerSender
        {
            Outgoing = _options.Outgoing,
            Sealed = _options.Sealed,
            NewKeysSealed = () => _exchange!.OnNewKeysSealed(),
            PacketWritten = OnPacketWritten,
            StreamFailed = ResumeReading,
            HookFailed = Fail,
        };
        _exchange = new SshServerPeerExchange(_options, _sender);
        _login = new SshServerPeerLogin(_options, _sender, _exchange);
        _channels = new SshServerPeerChannels(_options, _sender, Fail);
        Wire = new MemoryDuplex(time: _options.Time);
        Route = new PeerRoute(this);
    }

    // The connection of Route. First is the client's end.
    public MemoryDuplex Wire { get; }

    // Starts the server and hands out the client's end of Wire, once. It reports the phase Connecting, as a route does.
    public ConnectionRoute Route { get; }

    // Ends when the connection has, however that came. It faults with the server's own error: a client that broke the
    // protocol, or a program or a hook of the test that threw.
    public Task Completion => _completion.Task;

    // Sessions that are open and that the client has not closed.
    public int OpenSessions => _channels.OpenSessions;

    // What the next key exchange proves the host with.
    public IReadOnlyList<SshPrivateKey> HostKeys
    {
        get => _exchange.HostKeys;
        set => _exchange.HostKeys = value;
    }

    // The certificates over those keys that the next key exchange may show.
    public IReadOnlyList<SshCertificate> HostCertificates
    {
        get => _exchange.HostCertificates;
        set => _exchange.HostCertificates = value;
    }

    // The hash of the first key exchange, which is what the host proves itself with there. It is set before the KEXREPLY leaves.
    public ReadOnlyMemory<byte> SessionId => _exchange.SessionId;

    // What the client asked for in its last group exchange, in bits of the modulus. Null before the first.
    public (uint Least, uint Wanted, uint Most)? GroupRequest => _exchange.GroupRequest;

    // The algorithms of the requests to log in with a key that were refused, for whatever reason and with or without a signature,
    // by the names the client gave, in their order. A copy.
    public IReadOnlyList<string> RefusedAlgorithms => _login.RefusedAlgorithms;

    // In place of Route: serves the client on this stream, which it disposes of, and returns as Completion does. A token that
    // is cancelled cuts the connection.
    public async Task ServeAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Start(stream);
        using CancellationTokenRegistration registration = cancellationToken.UnsafeRegister(
            static state => ((SshServerPeer)state!).Cut(),
            this
        );
        await Completion.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    // The next payload with this number that the client sent, from the first on, each handed out once. What the server does
    // about a payload is done by then. When the connection has ended and none is left, it throws an EndOfStreamException. Of
    // the messages 93 to 95 only the first 64 KiB are kept.
    public Task<byte[]> ReceivedAsync(byte number, CancellationToken cancellationToken) =>
        _journal.NextAsync(number, cancellationToken);

    // Opens a channel to the client, which has to be logged in, and runs the program on it. `extra` is what stands behind the
    // maximum packet of CHANNEL_OPEN. False when the client has refused it, and true when the program has returned and both sides
    // have closed the channel. When the connection ends before that, it throws an IOException. The token ends the wait and leaves
    // the channel and its program as they are.
    public Task<bool> OpenAsync(
        string type,
        ReadOnlyMemory<byte> extra,
        Func<PeerSession, Task> program,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(program);
        return _channels.OpenAsync(type, extra, program, cancellationToken);
    }

    // Sends a payload of any kind at once, in a key exchange too, and past Outgoing. An empty one makes a packet without a
    // payload. Done when it was written.
    public Task SendAsync(ReadOnlyMemory<byte> payload)
    {
        Task written = _sender.EnqueueRawAsync(payload.Span);
        _sender.Flush();
        return written;
    }

    // Makes a key exchange that begins after this call. Done when both NEWKEYS have passed.
    public Task RekeyAsync() => _exchange.RekeyAsync();

    // Says why, and ends the connection.
    public async Task DisconnectAsync(uint code, string text)
    {
        using var message = new WireBuffer();
        WriteDisconnect(message, code, text);
        await SendAsync(message.Memory).ConfigureAwait(false);
        Cut();
    }

    // Stops taking packets, so that the client's writes wait once the wire is full. At most one read of the stream is still
    // under way.
    public void PauseReading() => _isPaused = true;

    public void ResumeReading()
    {
        _isPaused = false;
        _resumed.Set();
    }

    // Ends the connection without a word. The client still reads what is on the wire, and then the end or, on Wire, this very
    // exception. What was to be sent and is not on the wire yet is lost; SendAsync says when it is there.
    public void Cut(Exception? error = null)
    {
        Stream stream = Volatile.Read(ref _stream) ?? Wire.Second;
        if (error is not null && stream is MemoryDuplexStream wire)
        {
            wire.BreakWriting(error);
        }

        _ending.Cancel();
        stream.Dispose();
        _resumed.Set();
    }

    // Cuts the connection and waits for its end. It does not throw the server's own error, which Completion has.
    public async ValueTask DisposeAsync()
    {
        Cut();
        if (Interlocked.CompareExchange(ref _stream, Wire.Second, null) is null)
        {
            // It never started, and now it cannot any more.
            _completion.TrySetResult();
        }

        await _completion.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    internal void Start(Stream stream)
    {
        if (Interlocked.CompareExchange(ref _stream, stream, null) is not null)
        {
            throw new InvalidOperationException("A scripted server serves one connection.");
        }

        _ = Task.Run(() => RunAsync(stream));
    }

    private static void WriteDisconnect(WireBuffer message, uint code, string text)
    {
        message.WriteByte(SshMessage.Disconnect);
        message.WriteUInt32(code);
        message.WriteText(text);
        message.WriteText("");
    }

    // The failures of a stream whose other end has gone, or that was cut here.
    private static bool IsEndOfStream(Exception error) =>
        error is not RemoteException
        && error is IOException or SocketException or ObjectDisposedException or OperationCanceledException;

    private async Task RunAsync(Stream stream)
    {
        Exception? error = null;
        try
        {
            if (await SayWhoAsync(stream).ConfigureAwait(false))
            {
                _sender.Start(stream);
                await ReceiveAsync(stream).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            error = e;
            SayGoodbye(e);
        }

        await _ending.CancelAsync().ConfigureAwait(false);
        await stream.DisposeAsync().ConfigureAwait(false);
        _sender.Dispose();
        _exchange.End();
        _channels.End();
        error = Volatile.Read(ref _failure) ?? error;
        _journal.End(error);
        if (error is null)
        {
            _completion.SetResult();
        }
        else
        {
            // Nobody may be waiting for it.
            _completion.SetException(error);
            _ = _completion.Task.Exception;
        }
    }

    // A server says who it is without waiting for the client. False: the client has gone.
    private async Task<bool> SayWhoAsync(Stream stream)
    {
        try
        {
            foreach (string line in _options.LinesBefore.Append(_options.Identification))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\r\n"), _ending.Token).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception e) when (IsEndOfStream(e))
        {
            return false;
        }
    }

    // Returns when the client has said goodbye or gone, or the connection was cut here. A write that fails ends nothing by itself:
    // what the client had sent before it went, such as the DISCONNECT behind a key that it refuses, is still read.
    private async Task ReceiveAsync(Stream stream)
    {
        var identification = new SshIdentification(_options.Limits, maxLinesBefore: 0);
        using var opener = new PacketOpener(_options.Limits);
        byte[] buffer = new byte[ReceiveBufferSize];
        int start = 0;
        int end = 0;
        while (!_hasClientLeft)
        {
            while (_isPaused && !_ending.IsCancellationRequested)
            {
                await _resumed.WaitAsync().ConfigureAwait(false);
            }

            int needed = 0;
            if (!identification.Line.IsEmpty)
            {
                if (TryTakePacket(opener, buffer.AsSpan(start, end - start), out needed))
                {
                    start += needed;
                    continue;
                }
            }
            else if (identification.TryRead(buffer.AsSpan(start, end - start), out int consumed))
            {
                start += consumed;
                _exchange.ClientLine = identification.Line;
                if (_options.KexInitDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_options.KexInitDelay, _options.Time, _ending.Token)
                        .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }

                _exchange.BeginFirst();
                continue;
            }

            // What is left moves to the front. The opener has held the size of the packet against the limits.
            byte[] target = needed > buffer.Length ? new byte[needed] : buffer;
            buffer.AsSpan(start, end - start).CopyTo(target);
            buffer = target;
            end -= start;
            start = 0;

            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(end), _ending.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (IsEndOfStream(e))
            {
                return;
            }

            if (read == 0)
            {
                return;
            }

            end += read;
        }
    }

    // Takes the packet in front, if it is whole, and says how many bytes it is or has to be. The payload is kept behind its
    // effects, so whoever receives it finds them there.
    private bool TryTakePacket(PacketOpener opener, Span<byte> received, out int size)
    {
        if (!opener.TryOpen(received, out ReadOnlySpan<byte> payload, out size))
        {
            return false;
        }

        try
        {
            Dispatch(payload, opener.SequenceNumber - 1, opener);
        }
        finally
        {
            _journal.Add(payload);
        }

        return true;
    }

    // What a client may send depends on where its side of a key exchange and the login stand (RFC 4253 section 7.1, RFC 4252
    // section 6, and draft-ietf-sshm-strict-kex for the first exchange).
    private void Dispatch(ReadOnlySpan<byte> payload, uint sequenceNumber, PacketOpener opener)
    {
        byte number = payload[0];
        switch (number)
        {
            case SshMessage.Disconnect:
                _hasClientLeft = true;
                return;
            case SshMessage.Ignore or SshMessage.Unimplemented or SshMessage.Debug:
                Require(!_exchange.IsFirst || !_exchange.IsStrict, number, "inside a strict key exchange");
                return;
            case SshMessage.KexInit or SshMessage.NewKeys or (>= SshMessage.KexFirst and <= SshMessage.KexLast):
                _exchange.OnPacket(payload, sequenceNumber, opener);
                return;
        }

        Require(!_exchange.IsClientInExchange, number, "between its KEXINIT and its NEWKEYS, or before them");
        switch (number)
        {
            case SshMessage.ExtInfo or SshMessage.Pong:
                // Nothing that a client announces changes what this server does, and a PONG answers a PING of the test.
                break;
            case SshMessage.ServiceRequest or SshMessage.UserAuthRequest or SshMessage.UserAuthInfoResponse:
                _login.OnPacket(payload);
                break;
            case >= SshMessage.GlobalRequest and <= SshMessage.ChannelFailure:
                Require(_login.IsDone, number, "before it logged in");
                _channels.OnPacket(payload);
                break;
            default:
                Require(number >= 128, number, "which only a server sends or nobody does");
                SayUnimplemented(sequenceNumber);
                break;
        }
    }

    private static void Require(bool isRight, byte number, string fault)
    {
        if (!isRight)
        {
            throw new RemoteProtocolException($"The client broke the protocol: it sent message {number} {fault}.");
        }
    }

    private void SayUnimplemented(uint sequenceNumber)
    {
        using var message = new WireBuffer();
        message.WriteByte(SshMessage.Unimplemented);
        message.WriteUInt32(sequenceNumber);
        _sender.Enqueue(message.Span);
        _sender.Flush();
    }

    private void OnPacketWritten(long count)
    {
        if (count >= _options.RekeyAfterPackets)
        {
            _exchange.BeginIfIdle();
        }
    }

    // From a program or a hook, on whatever thread that is.
    private void Fail(Exception error)
    {
        if (Interlocked.CompareExchange(ref _failure, error, null) is null)
        {
            SayGoodbye(error);
            Cut();
        }
    }

    // Tells the client what the server's trouble is, if the wire takes it now.
    private void SayGoodbye(Exception error)
    {
        int code = error is RemoteProtocolException breach ? breach.CodeToSend : ByApplication;
        using var message = new WireBuffer();
        WriteDisconnect(message, (uint)code, $"{error.GetType().Name}: {error.Message}");
        _ = _sender.EnqueueRawAsync(message.Span);
        _sender.Flush();
    }
}
