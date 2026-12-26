using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Peers;

// The rules S1 to S3 of the packet seam, which stand at ISshPacketLink, and what a test does with the link.
public sealed class MemoryPacketLinkTests
{
    private static readonly RemoteEndpoint Peer = new("peer.test", 22);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task The_link_is_what_its_test_says()
    {
        var algorithms = new SshAlgorithms { MinimumRsaKeySize = 4096 };
        var limits = new RemoteLimits { MaxChannels = 3 };
        var clock = new ManualClock();
        await using var link = new MemoryPacketLink(algorithms, limits, clock);

        Assert.Same(algorithms, link.Algorithms);
        Assert.Same(limits, link.Limits);
        Assert.Same(clock, link.Time);
        Assert.Null(link.Logger);
        Assert.Equal(Peer, link.Endpoint);
        Assert.Equal(32, link.SessionId.Length);
        Assert.Equal(32_777, link.MaxPayloadLength);
        Assert.Same(SshServerExtensions.None, link.Extensions);
        var extensions = new SshServerExtensions { SignatureAlgorithms = ["rsa-sha2-256"] };
        link.Extensions = extensions;
        Assert.Same(extensions, link.Extensions);
        Assert.False(link.Closed.IsCompleted);

        // No key exchange has made these.
        Assert.True(link.HostKeyBlob.IsEmpty);
        Assert.True(link.HostKeySignature.IsEmpty);
        Assert.Empty(link.HostKeyAlgorithms);
        link.HostKeyBlob = new byte[] { 1, 2 };
        link.HostKeySignature = new byte[] { 3 };
        link.HostKeyAlgorithms = ["ssh-rsa"];
        ISshPacketLink seam = link;
        Assert.Equal(new byte[] { 1, 2 }, seam.HostKeyBlob.ToArray());
        Assert.Equal(new byte[] { 3 }, seam.HostKeySignature.ToArray());
        Assert.Equal(["ssh-rsa"], seam.HostKeyAlgorithms.AsEnumerable());
    }

    [Fact(Timeout = 30_000)]
    public async Task Payloads_pass_in_their_order_both_ways()
    {
        await using var link = new MemoryPacketLink();
        var handler = new Handler { Answers = payload => payload[0] != 77 };
        link.Deliver([80, 1]);
        link.Deliver([77]);
        link.Attach(handler);
        link.Deliver([81, 2, 3]);

        Assert.Equal(new byte[] { 80, 1 }, await handler.NextAsync());
        Assert.Equal(new byte[] { 77 }, await handler.NextAsync());
        Assert.Equal(new byte[] { 81, 2, 3 }, await handler.NextAsync());

        for (byte i = 1; i <= 100; i++)
        {
            handler.Send(link, [i]);
        }

        for (byte i = 1; i <= 100; i++)
        {
            Assert.Equal(new[] { i }, await link.ReceiveAsync(Token));
        }

        Assert.Equal(1, link.Unknown);
        Assert.Equal(32_777, handler.SpanLength);
    }

    // S1. The first TakePacket is still running when the second request comes, and says that it has nothing.
    [Fact(Timeout = 30_000)]
    public async Task A_request_made_during_a_round_starts_another_one()
    {
        await using var link = new MemoryPacketLink();
        using var entered = new SemaphoreSlim(0);
        using var goOn = new SemaphoreSlim(0);
        var handler = new Handler();
        int rounds = 0;
        handler.Taking = () =>
        {
            if (Interlocked.Increment(ref rounds) == 1)
            {
                entered.Release();
                goOn.Wait(Token);
                return false;
            }

            return true;
        };
        link.Attach(handler);
        await entered.WaitAsync(Token);

        // It returns although the loop is inside TakePacket: the loop is another flow.
        handler.Send(link, [90]);
        goOn.Release();

        Assert.Equal(new byte[] { 90 }, await link.ReceiveAsync(Token));
    }

    // S2: RequestSend and Abort may be called under a lock that OnPacket and TakePacket take as well.
    [Fact(Timeout = 30_000)]
    public async Task The_link_holds_no_lock_while_it_calls_a_handler()
    {
        await using var link = new MemoryPacketLink();
        var gate = new Lock();
        var handler = new Handler();
        handler.Taking = () =>
        {
            lock (gate)
            {
                return true;
            }
        };
        handler.Answers = payload =>
        {
            lock (gate)
            {
                handler.Send(link, payload);
                return true;
            }
        };
        link.Attach(handler);
        for (byte i = 1; i <= 50; i++)
        {
            link.Deliver([i]);
            lock (gate)
            {
                link.RequestSend();
            }
        }

        for (byte i = 1; i <= 50; i++)
        {
            Assert.Equal(new[] { i }, await link.ReceiveAsync(Token));
        }

        var cause = new RemoteProtocolException("a rule was broken");
        lock (gate)
        {
            link.Abort(cause);
        }

        Assert.Same(cause, await handler.Closed);
    }

    // S3. The handler is replaced inside OnPacket, as the login does it.
    [Fact(Timeout = 30_000)]
    public async Task What_follows_an_attach_goes_to_the_new_handler_alone()
    {
        await using var link = new MemoryPacketLink();
        var second = new Handler();
        var first = new Handler
        {
            Answers = payload =>
            {
                link.Attach(second);
                return true;
            },
        };
        second.Queue([91]);
        link.Attach(first);
        link.Deliver([52]);
        link.Deliver([80]);

        Assert.Equal(new byte[] { 52 }, await first.NextAsync());
        Assert.Equal(new byte[] { 80 }, await second.NextAsync());

        // The attach counts as a request.
        Assert.Equal(new byte[] { 91 }, await link.ReceiveAsync(Token));
        link.End(null);
        Assert.Null(await second.Closed);
        await link.Closed.WaitAsync(Token);
        Assert.Equal(1, first.Count);
        Assert.False(first.Closed.IsCompleted);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_handler_attached_to_a_closed_link_hears_of_it_at_once()
    {
        var cause = new RemoteConnectionException("the link was lost", isTransient: true, Peer);
        await using var link = new MemoryPacketLink();
        link.End(cause);
        Assert.Same(cause, await Record.ExceptionAsync(() => link.Closed.WaitAsync(Token)));

        var handler = new Handler();
        link.Attach(handler);

        Assert.True(handler.Closed.IsCompleted);
        Assert.Same(cause, await handler.Closed);
        link.RequestSend();
        link.Deliver([80]);
        Assert.Equal(0, handler.Count);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_close_and_an_attach_that_meet_tell_the_last_handler_once()
    {
        for (int round = 0; round < 200; round++)
        {
            var link = new MemoryPacketLink();
            var first = new Handler();
            var second = new Handler();
            link.Attach(first);
            using var start = new Barrier(2);
            Task closing = Task.Run(() =>
            {
                start.SignalAndWait(Token);
                link.End(null);
            });
            start.SignalAndWait(Token);
            link.Attach(second);
            await closing;
            await link.DisposeAsync();

            Assert.Null(await second.Closed);
            Assert.Equal(1, second.TimesClosed);
            Assert.True(first.TimesClosed <= 1);
        }
    }

    // Behind what came before it, as the end of a stream.
    [Fact(Timeout = 30_000)]
    public async Task An_end_hands_over_what_was_delivered_and_then_its_cause()
    {
        var cause = new RemoteConnectionException("the server has gone", isTransient: true, Peer);
        await using var link = new MemoryPacketLink();
        var handler = new Handler();
        handler.Queue([5]);
        link.Attach(handler);
        Assert.Equal(new byte[] { 5 }, await link.ReceiveAsync(Token));
        for (byte i = 1; i <= 100; i++)
        {
            link.Deliver([i]);
        }

        link.End(cause);
        link.Deliver([101]);
        link.Abort(new RemoteProtocolException("too late"));

        Assert.Same(cause, await handler.Closed);
        Assert.Same(cause, await Record.ExceptionAsync(() => link.Closed.WaitAsync(Token)));
        Assert.True(handler.Count <= 100);
        EndOfStreamException end = await Assert.ThrowsAsync<EndOfStreamException>(async () => await link.ReceiveAsync(Token));
        Assert.Same(cause, end.InnerException);
    }

    [Fact(Timeout = 30_000)]
    public async Task Everything_delivered_before_an_end_arrives()
    {
        await using var link = new MemoryPacketLink();
        var handler = new Handler();
        for (byte i = 1; i <= 100; i++)
        {
            link.Deliver([i]);
        }

        link.Attach(handler);
        link.End(null);
        link.Deliver([101]);

        await link.Closed.WaitAsync(Token);
        Assert.Equal(100, handler.Count);
        Assert.Null(await handler.Closed);
    }

    // OnClosed is the last call: it waits for a TakePacket that runs, and Closed waits for it.
    [Fact(Timeout = 30_000)]
    public async Task A_handler_is_told_of_the_close_after_its_last_call()
    {
        await using var link = new MemoryPacketLink();
        using var entered = new SemaphoreSlim(0);
        using var goOn = new SemaphoreSlim(0);
        var handler = new Handler();
        handler.Taking = () =>
        {
            entered.Release();
            goOn.Wait(Token);
            return true;
        };
        link.Attach(handler);
        await entered.WaitAsync(Token);

        var cause = new RemoteProtocolException("a rule was broken");
        link.Abort(cause);
        Assert.False(handler.Closed.IsCompleted);
        Assert.False(link.Closed.IsCompleted);
        goOn.Release();

        Assert.Same(cause, await handler.Closed);
        Assert.Same(cause, await Record.ExceptionAsync(() => link.Closed.WaitAsync(Token)));
        handler.Send(link, [90]);
        Assert.Equal(1, handler.TimesClosed);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task What_a_handler_throws_ends_the_link(bool receiving, bool isRemote)
    {
        Exception thrown = isRemote ? new RemoteException("a cause of its own", isTransient: false) : new FormatException();
        await using var link = new MemoryPacketLink();
        var handler = new Handler();
        if (receiving)
        {
            handler.Answers = _ => throw thrown;
            link.Deliver([80]);
        }
        else
        {
            handler.Taking = () => throw thrown;
        }

        link.Attach(handler);

        RemoteException? cause = await handler.Closed;
        Assert.Same(cause, await Record.ExceptionAsync(() => link.Closed.WaitAsync(Token)));
        if (isRemote)
        {
            Assert.Same(thrown, cause);
        }
        else
        {
            Assert.Same(thrown, Assert.IsType<RemoteProtocolException>(cause).InnerException);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task Held_sends_leave_when_they_are_let_go()
    {
        await using var link = new MemoryPacketLink();
        var handler = new Handler();
        link.Attach(handler);
        handler.Send(link, [1]);
        Assert.Equal(new byte[] { 1 }, await link.ReceiveAsync(Token));

        for (byte i = 2; i <= 50; i++)
        {
            link.HoldsSends = true;
            int taken = handler.TimesTaken;
            handler.Send(link, [i]);
            link.RequestSend();
            link.Deliver([i]);
            Assert.Equal(new[] { i }, await handler.NextAsync());
            Assert.Equal(taken, handler.TimesTaken);

            // Nobody asks again.
            link.HoldsSends = false;
            Assert.Equal(new[] { i }, await link.ReceiveAsync(Token));
        }
    }

    // RFC 4253 section 6.1. The transport refuses such a message before it is queued.
    [Theory(Timeout = 30_000)]
    [InlineData(94, 32_777, true)]
    [InlineData(98, 32_768, true)]
    [InlineData(98, 32_769, false)]
    public async Task Only_channel_data_is_longer_than_32_KiB(byte number, int length, bool isSent)
    {
        await using var link = new MemoryPacketLink();
        var handler = new Handler();
        link.Attach(handler);
        byte[] payload = new byte[length];
        payload[0] = number;
        handler.Send(link, payload);

        if (isSent)
        {
            Assert.Equal(payload, await link.ReceiveAsync(Token));
        }
        else
        {
            Assert.IsType<InvalidOperationException>((await handler.Closed)?.InnerException);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task An_echoing_link_is_a_server_that_grants_everything()
    {
        await using var link = new MemoryPacketLink { Echoes = true };
        var handler = new Handler();
        link.Attach(handler);

        // CHANNEL_OPEN of number 7, whose client takes 5 bytes in packets of at most 3.
        handler.Send(link, [90, .. String("session"), .. Number(7), .. Number(5), .. Number(3)]);
        byte[] confirmation = [91, .. Number(7), .. Number(7), .. Number(2 * 1024 * 1024), .. Number(32 * 1024)];
        Assert.Equal(confirmation, await handler.NextAsync());

        // Requests with and without the wish for a reply, on the connection and on the channel.
        handler.Send(link, [80, .. String("a"), 0]);
        handler.Send(link, [80, .. String("b"), 1, 9, 9]);
        handler.Send(link, [98, .. Number(7), .. String("shell"), 0]);
        handler.Send(link, [98, .. Number(7), .. String("shell"), 1]);
        Assert.Equal(new byte[] { 81 }, await handler.NextAsync());
        byte[] success = [99, .. Number(7)];
        Assert.Equal(success, await handler.NextAsync());

        // The data comes back in pieces that the client takes, each with the window it had used up.
        handler.Send(link, [94, .. Number(7), .. String("abcdefg")]);
        foreach (string piece in new[] { "abc", "de" })
        {
            byte[] data = [94, .. Number(7), .. String(piece)];
            byte[] window = [93, .. Number(7), .. Number((uint)piece.Length)];
            Assert.Equal(data, await handler.NextAsync());
            Assert.Equal(window, await handler.NextAsync());
        }

        handler.Send(link, [96, .. Number(7)]);
        handler.Send(link, [93, .. Number(7), .. Number(100)]);
        byte[] last = [94, .. Number(7), .. String("fg")];
        byte[] lastWindow = [93, .. Number(7), .. Number(2)];
        byte[] end = [96, .. Number(7)];
        Assert.Equal(last, await handler.NextAsync());
        Assert.Equal(lastWindow, await handler.NextAsync());
        Assert.Equal(end, await handler.NextAsync());

        handler.Send(link, [97, .. Number(7)]);
        byte[] close = [97, .. Number(7)];
        Assert.Equal(close, await handler.NextAsync());
        Assert.False(link.Closed.IsCompleted);
    }

    [Fact(Timeout = 30_000)]
    public async Task An_echoing_link_ends_with_a_client_that_breaks_the_protocol()
    {
        byte[][] breaches =
        [
            [94, .. Number(8), .. String("a")],
            [90, .. String("session"), .. Number(7), .. Number(5), .. Number(3)],
            [94, .. Number(7), .. Number(9), 1],
            [90, .. String("session"), .. Number(9), .. Number(5), .. Number(0)],
        ];
        foreach (byte[] breach in breaches)
        {
            await using var link = new MemoryPacketLink { Echoes = true };
            var handler = new Handler();
            link.Attach(handler);
            handler.Send(link, [90, .. String("session"), .. Number(7), .. Number(5), .. Number(3)]);
            _ = await handler.NextAsync();

            handler.Send(link, breach);

            Assert.IsType<RemoteProtocolException>(await handler.Closed);
        }
    }

    private static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] String(string text) => [.. Number((uint)text.Length), .. text.Select(static c => (byte)c)];

    // Keeps what it is given and sends what the test puts in.
    private sealed class Handler : ISshPacketHandler
    {
        private readonly ConcurrentQueue<byte[]> _toSend = new();
        private readonly Channel<byte[]> _received = Channel.CreateUnbounded<byte[]>();
        private readonly TaskCompletionSource<RemoteException?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;
        private int _timesClosed;
        private int _timesTaken;

        // What OnPacket returns, and whether TakePacket gives what is waiting.
        public Func<byte[], bool> Answers { get; set; } = static _ => true;

        public Func<bool> Taking { get; set; } = static () => true;

        public int Count => Volatile.Read(ref _count);

        public int TimesClosed => Volatile.Read(ref _timesClosed);

        public int TimesTaken => Volatile.Read(ref _timesTaken);

        public int SpanLength { get; private set; }

        public Task<RemoteException?> Closed => _closed.Task.WaitAsync(Token);

        public async Task<byte[]> NextAsync() => await _received.Reader.ReadAsync(Token);

        public void Queue(byte[] payload) => _toSend.Enqueue(payload);

        public void Send(MemoryPacketLink link, byte[] payload)
        {
            Queue(payload);
            link.RequestSend();
        }

        public bool OnPacket(ReadOnlySpan<byte> payload)
        {
            Assert.Equal(0, TimesClosed);
            byte[] copy = payload.ToArray();
            bool isKnown = Answers(copy);
            Interlocked.Increment(ref _count);
            _received.Writer.TryWrite(copy);
            return isKnown;
        }

        public int TakePacket(Span<byte> destination)
        {
            Assert.Equal(0, TimesClosed);
            Interlocked.Increment(ref _timesTaken);
            SpanLength = destination.Length;
            if (!Taking() || !_toSend.TryDequeue(out byte[]? payload))
            {
                return 0;
            }

            payload.CopyTo(destination);
            return payload.Length;
        }

        public void OnClosed(RemoteException? cause)
        {
            Interlocked.Increment(ref _timesClosed);
            _closed.TrySetResult(cause);
        }
    }
}

[Collection(PeerAllocationsDefinition.Name)]
public sealed class MemoryPacketLinkAllocationTests(ITestOutputHelper output)
{
    [Fact(Timeout = 60_000)]
    public async Task An_echo_allocates_nothing()
    {
        const int Rounds = 200;
        await using var link = new MemoryPacketLink { Echoes = true };
        var typist = new Typist();
        link.Attach(typist);

        // An answer that got lost must not keep the test beyond its time, which would end the run of all the others.
        using CancellationTokenRegistration timeUp = TestContext.Current.CancellationToken.Register(() => typist.OnClosed(null));
        link.RequestSend();
        await typist.AnsweredAsync();
        long best = long.MaxValue;
        for (int run = 0; run <= 5; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int round = 0; round < Rounds; round++)
            {
                typist.Press();
                link.RequestSend();
                await typist.AnsweredAsync();
            }

            // The first run warms up.
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        Assert.Equal(6 * Rounds, typist.Count);
        output.WriteLine($"best of five: {best} bytes");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.Equal(0, best);
        }
    }

    // Opens a channel, then sends one byte at each press and waits for it to come back.
    private sealed class Typist : ISshPacketHandler
    {
        private static readonly byte[] Open = [90, 0, 0, 0, 7, .. "session"u8, 0, 0, 0, 1, 0, 32, 0, 0, 0, 0, 128, 0];
        private static readonly byte[] Key = [94, 0, 0, 0, 1, 0, 0, 0, 1, 42];
        private readonly AsyncSignal _answered = new();
        private volatile bool _isClosed;
        private bool _isOpen;
        private int _pressed;
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Press() => Volatile.Write(ref _pressed, 1);

        public ValueTask AnsweredAsync()
        {
            ObjectDisposedException.ThrowIf(_isClosed, this);
            return _answered.WaitAsync();
        }

        public bool OnPacket(ReadOnlySpan<byte> payload)
        {
            switch (payload[0])
            {
                case 91:
                    _answered.Set();
                    return true;
                case 94 when payload.SequenceEqual(Key):
                    Interlocked.Increment(ref _count);
                    _answered.Set();
                    return true;
                default:
                    // The window of one byte.
                    return payload[0] == 93;
            }
        }

        public int TakePacket(Span<byte> destination)
        {
            if (!_isOpen)
            {
                _isOpen = true;
                Open.CopyTo(destination);
                return Open.Length;
            }

            if (Interlocked.Exchange(ref _pressed, 0) == 0)
            {
                return 0;
            }

            Key.CopyTo(destination);
            return Key.Length;
        }

        // Ends the wait for an answer that does not come any more, and every later one.
        public void OnClosed(RemoteException? cause)
        {
            _isClosed = true;
            _answered.Set();
        }
    }
}
