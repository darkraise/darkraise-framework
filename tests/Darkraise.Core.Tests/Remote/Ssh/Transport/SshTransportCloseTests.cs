using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// How a connection ends: once, for the first reason, within a bound, and with one word to everybody who waits for it.
public sealed class SshTransportCloseTests
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 30_000)]
    public async Task Disposing_says_goodbye_and_closes_the_stream_once()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        SshTransport transport = run.Transport;
        bool? wasClosedBefore = null;
        handler.Closing = () => wasClosedBefore = transport.Closed.IsCompleted;

        Task first = transport.DisposeAsync().AsTask();
        Task second = transport.DisposeAsync().AsTask();
        await second;
        await first;

        Assert.True(transport.Closed.IsCompletedSuccessfully);
        Assert.Null(await handler.Closed);
        Assert.False(wasClosedBefore);
        Assert.False(handler.WasCalledOutOfOrder);
        Assert.Equal(1, run.Wire.Disposals);
        Assert.False(run.Wire.IsReading);
        Assert.Equal(11u, TransportMessage.DisconnectCode(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token)));

        // A closed link ignores whatever comes later.
        transport.RequestSend();
        transport.RequestRekey();
        transport.Abort(new RemoteProtocolException("It is too late for this."));
        await transport.DisposeAsync();
        Assert.True(transport.Closed.IsCompletedSuccessfully);
        Assert.Equal(1, handler.Closings);
        await run.EndAsync();
    }

    // The layer above found a breach, inside OnPacket and under a lock of its own. The first cause stands, whatever follows, and
    // the server hears the code for it and never the text.
    [Theory(Timeout = 30_000)]
    [InlineData("a breach", 2u)]
    [InlineData("a key exchange that failed", 3u)]
    [InlineData("a host key", 9u)]
    [InlineData("anything else", 11u)]
    public async Task What_the_layer_above_aborts_with_is_the_cause(string kind, uint code)
    {
        RemoteException cause = kind switch
        {
            "a breach" => new RemoteProtocolException("The secret is 1234."),
            "a key exchange that failed" => KeyExchangeMethod.Failure("The secret is 1234.", TransportRun.Endpoint),
            "a host key" => new SshHostKeyException(
                "The secret is 1234.",
                new HostKeyContext(TransportRun.Endpoint, PeerKeys.Ed25519Host.PublicKey)
            ),
            _ => new RemoteTimeoutException("The secret is 1234."),
        };
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        var layer = new Lock();
        handler.Receiving = _ =>
        {
            lock (layer)
            {
                run.Transport.Abort(cause);
                run.Transport.Abort(new RemoteProtocolException("Another one."));
                run.Transport.RequestSend();
            }
        };

        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));

        Assert.Same(cause, await Assert.ThrowsAnyAsync<RemoteException>(() => run.Transport.Closed));
        Assert.Same(cause, await handler.Closed);
        Assert.False(handler.WasCalledOutOfOrder);
        Assert.Equal(code, TransportMessage.DisconnectCode(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token)));
        Assert.Equal(1, run.Wire.Disposals);
    }

    // The three messages have arrived in one piece. Once the first has made the layer above abort, it gets no other.
    [Fact(Timeout = 30_000)]
    public async Task Nothing_is_delivered_behind_an_abort()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        var sent = new ManualResetEventSlim();
        handler.Receiving = _ =>
        {
            sent.Wait(TimeSpan.FromSeconds(20), CancellationToken.None);
            run.Transport.Abort(new RemoteProtocolException("One is enough."));
        };

        byte[] marker = TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false);
        await run.Peer.SendAsync(marker);
        await run.Peer.SendAsync(marker);
        await run.Peer.SendAsync(marker);
        sent.Set();

        await handler.Closed.WaitAsync(Token);
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        await Assert.ThrowsAsync<ChannelClosedException>(() => handler.ReceiveAsync());
    }

    // No loop dies in silence: whatever leaves the handler ends the connection, and one that is no exception of the module stands
    // inside one that is.
    [Theory(Timeout = 30_000)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task What_the_handler_throws_ends_the_connection(bool whileItReceives, bool isOurs)
    {
        Exception thrown = isOurs ? new RemoteProtocolException("Ours.") : new InvalidOperationException("Not ours.");
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();

        if (whileItReceives)
        {
            handler.Receiving = _ => throw thrown;
            await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        }
        else
        {
            handler.Taking = () => throw thrown;
            run.Transport.RequestSend();
        }

        RemoteProtocolException cause = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Same(thrown, isOurs ? cause : cause.InnerException);
        Assert.Same(cause, await handler.Closed);
        Assert.Equal(2u, TransportMessage.DisconnectCode(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token)));
    }

    // What was sealed in the same round has used its numbers, and without it the server could not open the DISCONNECT behind.
    [Fact(Timeout = 30_000)]
    public async Task What_left_the_handler_before_it_threw_still_goes_out()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        await run.StopWritingAsync();
        int calls = 0;
        handler.Taking = () =>
        {
            if (++calls == 2)
            {
                throw new InvalidOperationException("Not ours.");
            }
        };
        handler.Send(TransportMessage.GlobalRequest("before@peer.test", wantsReply: false));

        run.Wire.GoOnWriting();

        await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        Assert.Equal(
            TransportMessage.GlobalRequest("before@peer.test", wantsReply: false),
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token)
        );
        Assert.Equal(2u, TransportMessage.DisconnectCode(await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token)));
    }

    // A handler that calls back from another thread and waits for it would hang if a lock were held during its call.
    [Fact(Timeout = 30_000)]
    public async Task No_lock_is_held_while_the_handler_is_called()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        SshTransport transport = run.Transport;
        var last = new TransportHandler(transport);
        int calls = 0;
        int asks = 0;
        handler.Receiving = _ => CallFromElsewhere(transport.RequestRekey);
        handler.Taking = () =>
        {
            // Once, for every exchange is followed by another call.
            if (Interlocked.Increment(ref asks) == 1)
            {
                CallFromElsewhere(transport.RequestRekey);
            }
        };
        handler.Closing = () => CallFromElsewhere(() => transport.Attach(last));

        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        transport.RequestSend();
        await TransportRun.UntilAsync(() => Volatile.Read(ref calls) >= 2);
        await transport.DisposeAsync();

        Assert.Equal(1, last.Closings);
        await run.Peer.Completion.WaitAsync(Token);

        void CallFromElsewhere(Action call)
        {
            Assert.True(Task.Run(call, CancellationToken.None).Wait(TimeSpan.FromSeconds(10), CancellationToken.None));
            Interlocked.Increment(ref calls);
        }
    }

    // Behind what the server sent its stream ends. That may be a restart, so the same attempt may succeed later.
    [Fact(Timeout = 30_000)]
    public async Task The_end_of_the_stream_is_a_lost_connection()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        int writes = run.Wire.Writes.Length;

        run.Peer.Cut();

        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.True(lost.IsTransient);
        Assert.Null(lost.DisconnectCode);
        Assert.Null(lost.Phase);
        Assert.Equal(TransportRun.Endpoint, lost.Endpoint);
        Assert.Same(lost, await handler.Closed);

        // Nobody is left who could read a goodbye.
        Assert.Equal(writes, run.Wire.Writes.Length);
    }

    // Until the user is logged in, whoever made the connection hears that it was the login which did not come to its end.
    [Theory(Timeout = 30_000)]
    [InlineData("the stream ends")]
    [InlineData("the server says goodbye")]
    [InlineData("a read fails")]
    [InlineData("a write fails")]
    public async Task A_connection_that_is_lost_during_the_login_names_that_phase(string how)
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);

        switch (how)
        {
            case "the stream ends":
                run.Peer.Cut();
                break;
            case "the server says goodbye":
                await run.Peer.DisconnectAsync(12, "Too many users");
                break;
            case "a read fails":
                run.Peer.Cut(new IOException("The cable is out."));
                break;
            default:
                await FailAWriteAsync(run, new IOException("Nobody reads."));
                _clock.Advance(Grace);
                break;
        }

        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.Authentication, lost.Phase);
        Assert.Equal(TransportRun.Endpoint, lost.Endpoint);
        Assert.Same(lost, await handler.Closed);
    }

    // The stream may run through another connection of the module. What ended that one is what ended this one.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_read_throws_is_the_cause_or_stands_inside_it(bool isOurs)
    {
        Exception thrown = isOurs
            ? new RemoteTimeoutException("The jump host is silent.") { Phase = RemotePhase.KeepAlive }
            : new IOException("The cable is out.");
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();

        run.Peer.Cut(thrown);

        RemoteException cause = await Assert.ThrowsAnyAsync<RemoteException>(() => run.Transport.Closed);
        if (isOurs)
        {
            Assert.Same(thrown, cause);
        }
        else
        {
            Assert.Same(thrown, Assert.IsType<RemoteConnectionException>(cause).InnerException);
            Assert.True(cause.IsTransient);
            Assert.Contains("broke while reading: IOException", cause.Message, StringComparison.Ordinal);
        }

        Assert.Same(cause, await handler.Closed);
    }

    // A server that has had enough says why and closes with this side's bytes unread, and then the write often fails before the
    // reason has been read. The reason is the cause all the same, and what came before it is delivered.
    [Fact(Timeout = 30_000)]
    public async Task A_write_that_fails_does_not_hide_why_the_server_left()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        await FailAWriteAsync(run, new IOException("Nobody reads."));

        await run.Peer.SendAsync(TransportMessage.GlobalRequest("last words", wantsReply: false));
        await run.Peer.DisconnectAsync(2, "Too many authentication failures");

        RemoteConnectionException goodbye = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.Equal(2, goodbye.DisconnectCode);
        Assert.False(goodbye.IsTransient);
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        Assert.Same(goodbye, await handler.Closed);
        Assert.False(handler.WasCalledOutOfOrder);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_write_that_fails_is_the_cause_when_nothing_else_is_heard(bool isOurs)
    {
        Exception thrown = isOurs ? new RemoteTimeoutException("The jump host is silent.") : new IOException("Nobody reads.");
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        await FailAWriteAsync(run, thrown);
        _clock.Advance(Grace - Tick);
        Assert.False(run.Transport.Closed.IsCompleted);

        _clock.Advance(Tick);

        RemoteException cause = await Assert.ThrowsAnyAsync<RemoteException>(() => run.Transport.Closed);
        Assert.True(cause.IsTransient);
        if (isOurs)
        {
            Assert.Same(thrown, cause);
        }
        else
        {
            Assert.Same(thrown, Assert.IsType<RemoteConnectionException>(cause).InnerException);
            Assert.Contains("broke while writing: IOException", cause.Message, StringComparison.Ordinal);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_that_does_not_read_gets_a_second_for_the_goodbye_and_no_more()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        await run.StopWritingAsync();

        Task closing = run.Transport.DisposeAsync().AsTask();
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
        _clock.Advance(Grace - Tick);
        Assert.False(closing.IsCompleted);
        Assert.Equal(0, run.Wire.Disposals);
        _clock.Advance(Tick);
        await closing;

        Assert.Equal(1, run.Wire.Disposals);
        Assert.False(run.Wire.IsWriting);
        Assert.False(run.Wire.IsReading);
        Assert.Null(await handler.Closed);
    }

    // A clock keeps what its timers refer to, and that would be the whole connection. The end comes here in the middle of an
    // exchange, when each of the three timers runs.
    [Fact(Timeout = 30_000)]
    public async Task The_end_leaves_no_timer_behind()
    {
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload => payload.Span[0] == SshMessage.KexInit && Volatile.Read(ref hasLoggedIn) ? [] : [payload],
        };
        await using var run = new TransportRun(_clock, server)
        {
            RekeyAfter = TimeSpan.FromHours(1),
            KeepAliveInterval = TimeSpan.FromSeconds(30),
        };
        await run.LogInAsync();
        await run.Peer.ReceivedAsync(SshMessage.KexInit, Token);
        Volatile.Write(ref hasLoggedIn, true);
        run.Transport.RequestRekey();
        await run.Peer.ReceivedAsync(SshMessage.KexInit, Token);
        Assert.Equal(3, _clock.Armed);

        await run.Transport.DisposeAsync();

        // The close itself has waited on the clock, and such a wait may take back its timer a moment after it is over.
        _clock.Advance(Grace);
        Assert.Equal(0, _clock.Armed);
    }

    // What the caller of the connect has in its flow, such as the scope of its logger, is not that of a connection which goes on
    // behind the call.
    [Fact(Timeout = 30_000)]
    public async Task The_loops_do_not_carry_the_async_locals_of_the_caller()
    {
        var local = new AsyncLocal<string?> { Value = "of the caller" };
        var seen = new ConcurrentDictionary<string, string?>();
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        handler.Receiving = _ => seen["receiving"] = local.Value;
        handler.Taking = () => seen["sending"] = local.Value;
        handler.Closing = () => seen["closing"] = local.Value;

        await run.RoundTripAsync();
        await run.EndAsync();

        Assert.Equal("of the caller", local.Value);
        Assert.Equal(["closing", "receiving", "sending"], seen.Keys.Order());
        Assert.All(seen.Values, Assert.Null);
    }

    // An application's route may return a stream that goes on reading when it is disposed. The close leaves it alone after
    // another second, and what it reads later reaches nobody.
    [Fact(Timeout = 30_000)]
    public async Task A_stream_that_ignores_its_disposal_holds_nobody_up()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        run.Wire.IgnoresDispose = true;
        run.Peer.PauseReading();

        // The login is done while its last packet is still being handled, and an end that came then would find no read.
        await TransportRun.UntilAsync(() => run.Wire.IsReading);

        Task closing = run.Transport.DisposeAsync().AsTask();
        await TransportRun.UntilAsync(() => run.Wire.Disposals == 1);
        Assert.False(closing.IsCompleted);

        // The close may begin to count that second a moment after it has disposed the stream.
        await TransportRun.UntilAsync(() =>
        {
            _clock.Advance(Grace);
            return closing.IsCompleted;
        });
        await closing;
        Assert.True(run.Transport.Closed.IsCompletedSuccessfully);
        Assert.True(run.Wire.IsReading);

        await run.Peer.SendAsync(TransportMessage.GlobalRequest("late@peer.test", wantsReply: false));
        await TransportRun.UntilAsync(() => !run.Wire.IsReading);
        await Assert.ThrowsAsync<ChannelClosedException>(() => handler.ReceiveAsync());
        Assert.Equal(1, handler.Closings);
        Assert.False(handler.WasCalledOutOfOrder);
    }

    // A cipher has one owner, who clears its keys when done: the send loop that seals with it, however late that loop ends, and
    // the outbox while it waits there. One that comes behind the end is cleared at once.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_clears_every_cipher_but_none_that_is_in_use(bool isLeftBehind)
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        var inUse = new CountingCipher();
        var waiting = new CountingCipher();
        var late = new CountingCipher();
        run.Wire.IgnoresDispose = isLeftBehind;
        run.Wire.HoldWrites();
        run.Transport.SendNewKeys(inUse);
        await TransportRun.UntilAsync(() => run.Wire.IsHolding);
        run.Transport.SendNewKeys(waiting);

        Task closing = run.Transport.DisposeAsync().AsTask();
        run.Transport.SendNewKeys(late);
        if (isLeftBehind)
        {
            await TransportRun.UntilAsync(() =>
            {
                _clock.Advance(Grace);
                return closing.IsCompleted;
            });
        }

        Assert.Equal((0, 1, 1), (inUse.Disposals, waiting.Disposals, late.Disposals));

        run.Wire.GoOnWriting();
        await closing.WaitAsync(Token);
        await TransportRun.UntilAsync(() => inUse.Disposals > 0);

        // The DISCONNECT was sealed with it before.
        Assert.Equal((1, 1), (inUse.Seals, inUse.Disposals));
    }

    // What the receive loop has of the keys: those that an exchange was begun with, which go as soon as it has made its ciphers,
    // the cipher behind a NEWKEYS that has not come, and the one that opens the packets. Whatever is left goes when the loop ends.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_receive_loop_clears_the_keys_of_an_exchange_that_does_not_end(bool isAnswered)
    {
        SshTransportReceiver? receiver = null;
        var begun = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload =>
            {
                byte number = payload.Span[0];
                if (Volatile.Read(ref receiver) is not { } waiting || number is not (SshMessage.KexReply or SshMessage.NewKeys))
                {
                    return [payload];
                }

                if (number == SshMessage.KexReply)
                {
                    begun.SetResult(PrivateKeyOf(KeyOf((CurveKeyExchange)MethodOf(ExchangeOf(waiting)!))));
                }

                return isAnswered && number == SshMessage.KexReply ? [payload] : [];
            },
        };
        await using var run = new TransportRun(_clock, server);
        await run.LogInAsync();
        SshTransportReceiver held = run.Transport.Receiver;
        Volatile.Write(ref receiver, held);
        run.Transport.RequestRekey();
        byte[] privateKey = await begun.Task.WaitAsync(Token);
        PacketCipher[] ciphers = [CipherOf(OpenerOf(held))];
        if (isAnswered)
        {
            await TransportRun.UntilAsync(() => Volatile.Read(ref ExchangeOf(held)) is null);
            ciphers = [.. ciphers, NextKeysOf(held)!];
        }

        Assert.Equal(!isAnswered, privateKey.AsSpan().ContainsAnyExcept((byte)0));

        await run.Transport.DisposeAsync();

        Assert.False(privateKey.AsSpan().ContainsAnyExcept((byte)0));
        Assert.All(ciphers, static cipher => Assert.Throws<ObjectDisposedException>(() => cipher.TryOpen(0, new byte[64])));
    }

    // The connection may end between the connect's return and the first Attach, and between one layer and the next.
    [Fact(Timeout = 30_000)]
    public async Task A_layer_that_comes_too_late_is_told_at_once()
    {
        await using var run = new TransportRun(_clock);
        SshTransport transport = await run.ConnectAsync();
        run.Peer.Cut();
        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() => transport.Closed);

        foreach (TransportHandler late in new[] { new TransportHandler(transport), new TransportHandler(transport) })
        {
            transport.Attach(late);

            Assert.True(late.Closed.IsCompletedSuccessfully);
            Assert.Same(lost, await late.Closed);
            Assert.Equal(1, late.Closings);
        }
    }

    // A layer that is replaced gets nothing more, not even the end.
    [Fact(Timeout = 30_000)]
    public async Task A_layer_that_was_replaced_hears_nothing_more()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler first = await run.LogInAsync();
        var second = new TransportHandler(run.Transport);

        // Inside OnPacket, as the login does it. The packet behind this one goes to the new layer.
        first.Receiving = _ => run.Transport.Attach(second);
        byte[] marker = TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false);
        await run.Peer.SendAsync(marker);
        await run.Peer.SendAsync(marker);
        await second.ReceiveAsync(SshMessage.GlobalRequest);
        await first.ReceiveAsync(SshMessage.GlobalRequest);
        second.Send(TransportMessage.GlobalRequest("from the second", wantsReply: true));
        await second.ReceiveAsync(SshMessage.RequestSuccess);
        await run.EndAsync();

        Assert.Equal(1, second.Closings);
        Assert.Equal(0, first.Closings);
    }

    // Whoever comes first, the layer that was attached last is told once.
    [Fact(Timeout = 30_000)]
    public async Task A_layer_that_meets_the_end_is_told_exactly_once()
    {
        for (int round = 0; round < 20; round++)
        {
            await using var run = new TransportRun(_clock);
            TransportHandler first = await run.AttachAsync();
            SshTransport transport = run.Transport;
            var last = new TransportHandler(transport);
            using var start = new Barrier(2);

            Task closing = Task.Run(
                async () =>
                {
                    start.SignalAndWait(Token);
                    await transport.DisposeAsync();
                },
                Token
            );
            start.SignalAndWait(Token);
            Thread.SpinWait(round * 500);
            transport.Attach(last);
            await closing;

            Assert.Null(await last.Closed.WaitAsync(Token));
            Assert.Equal(1, last.Closings);
            Assert.InRange(first.Closings, 0, 1);
        }
    }

    // Closed faults with the cause, and perhaps nobody waits for it.
    [Fact(Timeout = 30_000)]
    public Task A_cause_that_nobody_asks_for_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            await using var run = new TransportRun(_clock);
            SshTransport transport = await run.ConnectAsync();
            transport.Abort(new RemoteConnectionException("The layer above gives up.", isTransient: false, innerException: late));
            await transport.DisposeAsync();
            Assert.True(transport.Closed.IsFaulted);
        });

    // Closed completes even if OnClosed throws, and what waits for it runs elsewhere: a continuation that blocks holds nobody up.
    [Fact(Timeout = 30_000)]
    public async Task Neither_a_handler_nor_a_waiter_holds_up_the_end()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        handler.Closing = static () => throw new InvalidOperationException("The layer above is broken.");
        var released = new ManualResetEventSlim();
        Task waiter = run.Transport.Closed.ContinueWith(
            _ => released.Wait(TimeSpan.FromSeconds(20), CancellationToken.None),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        await run.Transport.DisposeAsync();

        Assert.True(run.Transport.Closed.IsCompletedSuccessfully);
        Assert.False(waiter.IsCompleted);
        released.Set();
        await waiter.WaitAsync(Token);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_opener")]
    private static extern ref PacketOpener OpenerOf(SshTransportReceiver receiver);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_exchange")]
    private static extern ref SshTransportExchange? ExchangeOf(SshTransportReceiver receiver);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nextKeys")]
    private static extern ref PacketCipher? NextKeysOf(SshTransportReceiver receiver);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_cipher")]
    private static extern ref PacketCipher CipherOf(PacketOpener opener);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_method")]
    private static extern ref KeyExchangeMethod MethodOf(SshTransportExchange exchange);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_key")]
    private static extern ref KexX25519 KeyOf(CurveKeyExchange method);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_privateKey")]
    private static extern ref byte[] PrivateKeyOf(KexX25519 pair);

    // Makes the next write fail, and returns once the transport waits for what the server may still say.
    private async Task FailAWriteAsync(TransportRun run, Exception error)
    {
        run.Wire.FailWrites(error);
        run.Handler.Send(TransportMessage.GlobalRequest("lost@peer.test", wantsReply: false));
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
    }

    // Seals nothing, and counts.
    private sealed class CountingCipher : PacketCipher
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        public int Seals { get; private set; }

        internal override int HeaderSize => LengthFieldSize;

        internal override int BlockSize => 8;

        internal override bool CountsLengthField => true;

        internal override int TagSize => 0;

        internal override uint ReadLength(uint sequenceNumber, Span<byte> header) => throw new NotSupportedException();

        internal override bool TryOpen(uint sequenceNumber, Span<byte> packet) => throw new NotSupportedException();

        internal override void Seal(uint sequenceNumber, Span<byte> packet)
        {
            ObjectDisposedException.ThrowIf(Disposals > 0, this);
            Seals++;
        }

        public override void Dispose() => Interlocked.Increment(ref _disposals);
    }
}
