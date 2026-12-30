using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// New keys for a connection that is open: when they are made, how long that may take, and that nobody above notices.
public sealed class SshTransportRekeyTests
{
    private static readonly TimeSpan RekeyTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // What the first exchange settled holds for good. OpenSSH leaves the markers out of its later KEXINITs, and one that stands
    // there for the first time means nothing either: with strict key exchange the sequence numbers start again each time, and
    // without it they never do, which ChaCha20 and the HMACs would show.
    [Theory(Timeout = 30_000)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm, true)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm, false)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305, true)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr, true)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr, false)]
    public async Task New_keys_leave_everything_else_as_it_was(SshCipherAlgorithm cipher, bool isStrict)
    {
        var verifier = new TransportVerifier();
        string[] marker = [KexLists.OpenSshStrictServer];
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = isStrict ? marker : [],
            LaterMarkers = isStrict ? [] : marker,
        };
        await using var run = new TransportRun(_clock, server)
        {
            Verifier = verifier,
            Algorithms = TransportRun.Policy with { Ciphers = [cipher] },
        };
        await run.LogInAsync();
        byte[] session = run.Transport.SessionId.ToArray();
        byte[] hostKey = run.Transport.HostKeyBlob.ToArray();
        byte[] signature = run.Transport.HostKeySignature.ToArray();
        SshTransportInfo info = run.Transport.Info;

        run.Transport.RequestRekey();
        KexLists first = await OfferAsync(run);
        KexLists second = await OfferAsync(run);
        await run.RoundTripAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        KexLists third = await OfferAsync(run);
        await run.RoundTripAsync();

        Assert.Contains(KexLists.StrictClient, first.KeyExchanges);
        foreach (KexLists later in new[] { second, third })
        {
            Assert.Equal(first.ForRekey().KeyExchanges, later.KeyExchanges);
            Assert.DoesNotContain(KexLists.StrictClient, later.KeyExchanges);
            Assert.Equal(first.HostKeys, later.HostKeys);
            Assert.Equal(first.CiphersToServer, later.CiphersToServer);
            Assert.Equal(first.MacsToServer, later.MacsToServer);
        }

        Assert.Equal(session, run.Transport.SessionId.ToArray());
        Assert.NotEmpty(hostKey);
        Assert.Equal(hostKey, run.Transport.HostKeyBlob.ToArray());
        Assert.NotEmpty(signature);
        Assert.Equal(signature, run.Transport.HostKeySignature.ToArray());
        Assert.Same(info, run.Transport.Info);
        Assert.Equal(isStrict, info.StrictKeyExchange);
        Assert.Single(verifier.Asked);
        Assert.Single(verifier.KeyTypesAskedFor);
        await run.EndAsync();
    }

    // Either side may begin at any moment, so the two KEXINITs often cross.
    [Fact(Timeout = 30_000)]
    public async Task Both_sides_may_ask_for_new_keys_at_once()
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();

        for (int round = 0; round < 20; round++)
        {
            Task theirs = run.Peer.RekeyAsync();
            run.Transport.RequestRekey();
            await theirs.WaitAsync(Token);
            await run.RoundTripAsync();
        }

        await run.EndAsync();
    }

    // A megabyte goes to the server and comes back while the keys change every 64 KiB. The scripted server refuses anything but
    // the exchange between a KEXINIT and its NEWKEYS, and a byte that was lost or doubled would show here. It goes in eight turns:
    // between this side's NEWKEYS and a server's that comes late, all that waits may pass, and that begins no other exchange.
    [Theory(Timeout = 60_000)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305)]
    public async Task Data_flows_through_many_exchanges(SshCipherAlgorithm cipher)
    {
        await using var run = new TransportRun(_clock)
        {
            Algorithms = TransportRun.Policy with { Ciphers = [cipher] },
            RekeyAfterBytes = 64 * 1024,
        };
        TransportHandler handler = await run.LogInAsync();
        uint channel = await run.OpenEchoAsync();
        byte[] sent = new byte[1024 * 1024];
        new Random(1).NextBytes(sent);

        var echoed = new MemoryStream();
        foreach (byte[] turn in sent.Chunk(128 * 1024))
        {
            foreach (byte[] part in turn.Chunk(20_000))
            {
                handler.Send(TransportMessage.ChannelData(channel, part));
            }

            long due = echoed.Length + turn.Length;
            while (echoed.Length < due)
            {
                byte[] payload = await handler.ReceiveAsync();
                if (payload[0] == SshMessage.ChannelData)
                {
                    echoed.Write(payload.AsSpan(9));
                }
            }
        }

        Assert.True(sent.AsSpan().SequenceEqual(echoed.ToArray()));
        for (int exchange = 0; exchange < 8; exchange++)
        {
            await OfferAsync(run);
        }

        await run.EndAsync();
    }

    // OpenSSH ends a connection whose client asks for a second exchange during the login. What was due by then is made up for.
    [Theory(Timeout = 30_000)]
    [InlineData("a request")]
    [InlineData("the age of the keys")]
    [InlineData("what they have carried")]
    public async Task This_side_waits_with_new_keys_until_the_user_is_logged_in(string cause)
    {
        await using var run = new TransportRun(_clock)
        {
            RekeyAfter = cause == "the age of the keys" ? TimeSpan.FromHours(1) : Timeout.InfiniteTimeSpan,
            RekeyAfterBytes = cause == "what they have carried" ? 1 : long.MaxValue,
        };
        TransportHandler handler = await run.AttachAsync();
        if (cause == "a request")
        {
            run.Transport.RequestRekey();
        }

        _clock.Advance(TimeSpan.FromHours(1));
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        await OfferAsync(run);
        Task<KexLists> second = OfferAsync(run);
        Assert.False(second.IsCompleted);

        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
        await second;
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task The_keys_are_replaced_when_they_are_too_old()
    {
        await using var run = new TransportRun(_clock) { RekeyAfter = TimeSpan.FromHours(1) };
        await run.LogInAsync();
        await OfferAsync(run);

        // Each exchange sets the age back.
        for (int hour = 0; hour < 3; hour++)
        {
            await TransportRun.UntilAsync(() => _clock.Armed == 1);
            _clock.Advance(TimeSpan.FromHours(1) - Tick);
            await run.RoundTripAsync();
            Task<KexLists> next = OfferAsync(run);
            Assert.False(next.IsCompleted);
            _clock.Advance(Tick);
            await next;
            await run.RoundTripAsync();
        }

        await run.EndAsync();
    }

    // What either direction has carried counts, whoever sent it.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_keys_are_replaced_when_one_direction_has_carried_enough(bool isToServer)
    {
        await using var run = new TransportRun(_clock) { RekeyAfterBytes = 100_000 };
        TransportHandler handler = await run.LogInAsync();
        await OfferAsync(run);
        byte[] nothing = TransportMessage.Data(SshMessage.Ignore, 30_000);

        await SendAsync();
        await SendAsync();
        await SendAsync();
        await run.RoundTripAsync();
        Task<KexLists> next = OfferAsync(run);
        Assert.False(next.IsCompleted);
        await SendAsync();
        await next;
        await run.RoundTripAsync();
        await run.EndAsync();

        async Task SendAsync()
        {
            if (isToServer)
            {
                handler.Send(nothing);
            }
            else
            {
                await run.Peer.SendAsync(nothing);
            }
        }
    }

    // RFC 4344 section 3.1: 2^31 packets under one key, however short they are. No test sends that many.
    [Theory]
    [InlineData((1L << 31) - 1, 99, false)]
    [InlineData(1L << 31, 0, true)]
    [InlineData(1, 100, true)]
    public void Keys_are_worn_by_packets_as_by_bytes(long packets, long bytes, bool areWorn) =>
        Assert.Equal(areWorn, SshTransport.AreWorn(packets, bytes, rekeyAfterBytes: 100));

    // A server may begin before the login is over, and is answered.
    [Fact(Timeout = 30_000)]
    public async Task An_exchange_that_the_server_begins_during_the_login_is_answered()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);

        await run.Peer.RekeyAsync().WaitAsync(Token);

        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
        await run.EndAsync();
    }

    // Between its KEXINIT and its NEWKEYS a side may send IGNORE, DEBUG and UNIMPLEMENTED (RFC 4253 section 7.1), and strict key
    // exchange forbids them in the first exchange alone. The HMACs would show one that was not counted.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_means_nothing_may_stand_in_a_later_exchange(bool isStrict)
    {
        ReadOnlyMemory<byte>[] nothing =
        [
            TransportMessage.Data(SshMessage.Ignore, 4),
            TransportMessage.Of(
                SshMessage.Debug,
                static message =>
                {
                    message.WriteBoolean(true);
                    message.WriteText("Nothing to see here.");
                    message.WriteText("");
                }
            ),
            TransportMessage.Number(SshMessage.Unimplemented, 1_000),
        ];
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = isStrict ? [KexLists.OpenSshStrictServer] : [],
            Outgoing = payload =>
                payload.Span[0] is SshMessage.KexReply or SshMessage.NewKeys && Volatile.Read(ref hasLoggedIn)
                    ? [.. nothing, payload]
                    : [payload],
        };
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = TransportRun.Policy with { Ciphers = [SshCipherAlgorithm.Aes256Ctr] },
        };
        await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        await run.Peer.RekeyAsync().WaitAsync(Token);

        // The answer is the next thing that the layer above gets.
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    // The first request starts an exchange, and the second one, which finds it under way or over, another one behind it.
    [Fact(Timeout = 30_000)]
    public async Task Every_request_for_new_keys_makes_an_exchange_that_begins_after_it()
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        await OfferAsync(run);

        run.Transport.RequestRekey();
        run.Transport.RequestRekey();

        await OfferAsync(run);
        await OfferAsync(run);
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    // Between this side's KEXINIT and its NEWKEYS nothing leaves but the exchange and what must be answered at once. The server's
    // KEXINIT is withheld meanwhile. A message that it sent before it had this side's is delivered, and what the layer above
    // wants to send leaves behind the new keys although it asks only once.
    [Fact(Timeout = 30_000)]
    public async Task During_an_exchange_everything_else_waits()
    {
        byte[]? withheld = null;
        bool withholds = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload =>
            {
                if (payload.Span[0] != SshMessage.KexInit || !Volatile.Read(ref withholds))
                {
                    return [payload];
                }

                Volatile.Write(ref withheld, payload.ToArray());
                return [];
            },
        };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        int calls = 0;
        handler.Taking = () => Interlocked.Increment(ref calls);
        await OfferAsync(run);
        Volatile.Write(ref withholds, true);

        run.Transport.RequestRekey();
        await OfferAsync(run);
        int before = Volatile.Read(ref calls);
        handler.Send(TransportMessage.GlobalRequest("late@peer.test", wantsReply: true));
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("under-way@peer.test", wantsReply: false));
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ping, 4));
        await run.Peer.SendAsync(new byte[] { 200 });
        await run.Peer.ReceivedAsync(SshMessage.Unimplemented, Token);
        Assert.Equal(before, Volatile.Read(ref calls));
        Task<byte[]> late = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        Assert.False(late.IsCompleted);

        await run.Peer.SendAsync(Volatile.Read(ref withheld)!);
        await late;
        await handler.ReceiveAsync(SshMessage.RequestSuccess);

        // The PING had its chance: outside an exchange it is answered at once, and otherwise never.
        await run.RoundTripAsync();
        Assert.False(run.Peer.ReceivedAsync(SshMessage.Pong, Token).IsCompleted);
        await run.EndAsync();
    }

    // An answer to a PING and the question whether the server is still there may be owed already when an exchange begins, here
    // because the server did not read. The scripted server ends a connection that sends either between KEXINIT and NEWKEYS.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_transport_owes_by_itself_waits_for_the_new_keys(bool isAnswer)
    {
        await using var run = new TransportRun(_clock)
        {
            KeepAliveInterval = isAnswer ? TimeSpan.Zero : TimeSpan.FromSeconds(30),
        };
        TransportHandler handler = await run.LogInAsync();
        await TransportRun.UntilAsync(() => _clock.Armed == (isAnswer ? 0 : 1));
        await run.StopWritingAsync();
        if (isAnswer)
        {
            // Behind the marker the PING was taken in.
            await run.Peer.SendAsync(TransportMessage.Text(SshMessage.Ping, "in time"));
            await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
            await handler.ReceiveAsync(SshMessage.GlobalRequest);
        }
        else
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
        }

        run.Transport.RequestRekey();
        run.Wire.GoOnWriting();

        await OfferAsync(run);
        await OfferAsync(run);
        if (isAnswer)
        {
            Assert.Equal(TransportMessage.Text(SshMessage.Pong, "in time"), await run.Peer.ReceivedAsync(SshMessage.Pong, Token));
        }
        else
        {
            // The first one is what the server did not read.
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
            Assert.Equal(
                TransportMessage.GlobalRequest("keepalive@openssh.com", wantsReply: true),
                await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token)
            );
        }

        await run.RoundTripAsync();
        await run.EndAsync();
    }

    // The time runs from the moment the exchange is due.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_does_not_answer_a_KEXINIT_is_a_timeout()
    {
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload => payload.Span[0] == SshMessage.KexInit && Volatile.Read(ref hasLoggedIn) ? [] : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        run.Transport.RequestRekey();
        await OfferAsync(run);
        await OfferAsync(run);
        _clock.Advance(RekeyTimeout - Tick);
        Assert.False(run.Transport.Closed.IsCompleted);
        _clock.Advance(Tick);

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.Rekeying, late.Phase);
        Assert.Contains("Rekeying", late.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, late.Endpoint);
        Assert.Same(late, await handler.Closed);
    }

    // An exchange that the server begins and does not go on with has the same limit. It would hold up everything else for ever.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_begins_an_exchange_and_does_not_end_it_is_a_timeout()
    {
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload =>
                payload.Span[0] is SshMessage.KexReply or SshMessage.NewKeys && Volatile.Read(ref hasLoggedIn) ? [] : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        Task rekey = run.Peer.RekeyAsync();
        await OfferAsync(run);
        await OfferAsync(run);
        Assert.Equal(1, _clock.Armed);
        _clock.Advance(RekeyTimeout - Tick);
        Assert.False(run.Transport.Closed.IsCompleted);
        _clock.Advance(Tick);

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.Rekeying, late.Phase);
        Assert.Same(late, await handler.Closed);
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    // From a server that does not read the KEXINIT never leaves, and the time is up all the same.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_does_not_read_a_KEXINIT_is_a_timeout()
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        await run.StopWritingAsync();

        run.Transport.RequestRekey();
        _clock.Advance(RekeyTimeout);

        // The write that is stuck has another second.
        await _clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));
        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.Rekeying, late.Phase);
    }

    // This side's next KEXINIT, as the server got it.
    private static async Task<KexLists> OfferAsync(TransportRun run) =>
        KexInit.Read(await run.Peer.ReceivedAsync(SshMessage.KexInit, Token), RemoteLimits.Default).Lists;
}
