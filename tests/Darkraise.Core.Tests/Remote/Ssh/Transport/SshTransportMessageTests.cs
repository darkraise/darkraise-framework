using System.Buffers.Binary;
using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// Which messages the transport keeps to itself, which it hands on, and what it answers.
public sealed class SshTransportMessageTests
{
    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // RFC 8308 section 2.4: a server announces behind its first NEWKEYS and may do so again just before the login succeeds, and
    // the later message replaces the earlier one. Behind the login it has no more say.
    [Fact(Timeout = 30_000)]
    public async Task An_EXT_INFO_counts_until_the_user_is_logged_in()
    {
        var server = new SshServerPeerOptions { Time = _clock, SignatureAlgorithms = ["ssh-ed25519"] };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        Assert.Equal(["ssh-ed25519"], run.Transport.Extensions.SignatureAlgorithms!.AsEnumerable());

        await run.Peer.SendAsync(TransportMessage.ExtInfo("rsa-sha2-512,rsa-sha2-256"));
        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
        SshServerExtensions announced = run.Transport.Extensions;
        Assert.Equal(["rsa-sha2-512", "rsa-sha2-256"], announced.SignatureAlgorithms!.AsEnumerable());

        await run.Peer.SendAsync(TransportMessage.ExtInfo("ssh-ed25519"));
        await run.RoundTripAsync();
        Assert.Same(announced, run.Transport.Extensions);
        await run.EndAsync();
    }

    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Agent_forwarding_is_known_from_the_servers_announcement(bool isAnnounced)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            SignatureAlgorithms = ["ssh-ed25519"],
            AnnouncesAgentForward = isAnnounced,
        };
        await using var run = new TransportRun(_clock, server);

        await run.LogInAsync();

        Assert.Equal(isAnnounced, run.Transport.Extensions.AgentForward);
        Assert.Equal(["ssh-ed25519"], run.Transport.Extensions.SignatureAlgorithms!.AsEnumerable());
        await run.EndAsync();
    }

    // IGNORE, DEBUG and PONG say nothing, and an UNIMPLEMENTED for a message that asked nothing is only logged. The layer above
    // gets none of them.
    [Fact(Timeout = 30_000)]
    public async Task Messages_for_the_transport_reach_nobody_else()
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();

        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ignore, 100));
        await run.Peer.SendAsync(new byte[] { SshMessage.Debug, 1, 2, 3 });
        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Pong, 4));
        await run.Peer.SendAsync(TransportMessage.Number(SshMessage.Unimplemented, 1));

        await run.RoundTripAsync();
        await run.EndAsync();
    }

    // RFC 4253 section 11.4. The answer names the packet by its sequence number, which strict key exchange started again at the
    // server's NEWKEYS: SERVICE_ACCEPT was number 0 and USERAUTH_SUCCESS number 1. Without it the three packets of the first
    // exchange count too. 101 is a number that the layer above does not know, and the others are for nobody.
    [Theory(Timeout = 30_000)]
    [InlineData(true, 2u)]
    [InlineData(false, 5u)]
    public async Task Unknown_messages_are_answered_with_the_number_of_their_packet(bool isStrict, uint first)
    {
        byte[] numbers = [5, 8, 19, 22, 29, 101, 127, 128, 191, 194, 255];
        var server = new SshServerPeerOptions { Time = _clock, Markers = isStrict ? [KexLists.StrictServer] : [] };
        await using var run = new TransportRun(_clock, server);
        await run.LogInAsync();

        foreach (byte number in numbers)
        {
            await run.Peer.SendAsync(new byte[] { number, 1, 2, 3 });
        }

        for (uint sequenceNumber = first; sequenceNumber < first + numbers.Length; sequenceNumber++)
        {
            byte[] answer = await run.Peer.ReceivedAsync(SshMessage.Unimplemented, Token);
            Assert.Equal(TransportMessage.Number(SshMessage.Unimplemented, sequenceNumber), answer);
        }

        // The layer above has seen the two that are in its range.
        Assert.Equal(101, (await run.Handler.ReceiveAsync())[0]);
        Assert.Equal(127, (await run.Handler.ReceiveAsync())[0]);
        await run.RoundTripAsync();
        await run.EndAsync();
    }

    [Theory(Timeout = 30_000)]
    [InlineData(SshMessage.NewKeys)]
    [InlineData(SshMessage.KexFirst)]
    [InlineData(SshMessage.KexReply)]
    [InlineData(SshMessage.KexLast)]
    public async Task Outside_an_exchange_its_messages_end_the_connection(byte number)
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();

        await run.Peer.SendAsync(new[] { number });

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"message {number} outside a key exchange"),
            breach.Message,
            StringComparison.Ordinal
        );
        Assert.Same(breach, await handler.Closed);
    }

    // The client speaks first, so whatever a server says before anybody listens is out of place.
    [Theory(Timeout = 30_000)]
    [InlineData(SshMessage.ServiceAccept)]
    [InlineData(SshMessage.UserAuthSuccess)]
    [InlineData(SshMessage.ChannelOpen)]
    [InlineData((byte)127)]
    public async Task A_message_for_the_layer_above_before_there_is_one_ends_the_connection(byte number)
    {
        await using var run = new TransportRun(_clock);
        await run.ConnectAsync();

        await run.Peer.SendAsync(new[] { number });

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains("before it was asked for anything", breach.Message, StringComparison.Ordinal);
    }

    // A message ends where its fields end.
    [Theory(Timeout = 30_000)]
    [InlineData(new byte[] { SshMessage.Unimplemented, 0, 0, 0, 1, 0 })]
    [InlineData(new byte[] { SshMessage.Unimplemented, 0, 0, 0 })]
    [InlineData(new byte[] { SshMessage.Ping, 0, 0, 0, 2, 1 })]
    [InlineData(new byte[] { SshMessage.Ping, 0, 0, 0, 0, 1 })]
    [InlineData(new byte[] { SshMessage.KexInit, 1, 2, 3 })]
    [InlineData(new byte[] { SshMessage.Disconnect, 0, 0 })]
    public async Task A_message_with_too_few_or_too_many_bytes_ends_the_connection(byte[] payload)
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();

        await run.Peer.SendAsync(payload);

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains("is malformed", breach.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, breach.Endpoint);
    }

    // ping@openssh.com. The longest PONG has 32,768 bytes of payload, which is what every implementation takes, and two of those
    // are the 64 KiB that may be owed.
    [Fact(Timeout = 30_000)]
    public async Task A_PING_is_answered_with_its_data_after_the_login_only()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.AttachAsync();
        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.Ping, "too early"));
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);
        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);

        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ping, 32_764));
        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ping, 32_763));
        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.Ping, "in time"));

        Assert.Equal(TransportMessage.Data(SshMessage.Pong, 32_763), await run.Peer.ReceivedAsync(SshMessage.Pong, Token));
        Assert.Equal(TransportMessage.Text(SshMessage.Pong, "in time"), await run.Peer.ReceivedAsync(SshMessage.Pong, Token));
        await run.EndAsync();
    }

    // A server that pings without end and does not read gets no more of the memory than 64 KiB, or as many answers as may be
    // owed. The rest is dropped, as OpenSSH does, and the connection lives.
    [Theory(Timeout = 30_000)]
    [InlineData(0, 3_000, 1_024)]
    [InlineData(1_000, 500, 65)]
    [InlineData(32_763, 40, 2)]
    public async Task PINGs_without_end_are_dropped_while_the_server_does_not_read(int length, int count, int owed)
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        await run.StopWritingAsync();
        byte[] ping = TransportMessage.Data(SshMessage.Ping, length);

        for (int i = 0; i < count; i++)
        {
            await run.Peer.SendAsync(ping);
        }

        // Behind this one all of them have been taken in.
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        run.Wire.GoOnWriting();
        await run.RoundTripAsync();

        int answers = 0;
        Task<byte[]> pong;
        while ((pong = run.Peer.ReceivedAsync(SshMessage.Pong, Token)).IsCompletedSuccessfully)
        {
            answers++;
        }

        Assert.Equal(owed, answers);

        // The answers that have left make room for others.
        await run.Peer.SendAsync(ping);
        Assert.Equal(TransportMessage.Data(SshMessage.Pong, length), await pong);
        await run.EndAsync();
    }

    // An unknown message must be answered, so a server that sends them without end and does not read passes the limit.
    [Fact(Timeout = 30_000)]
    public async Task Answers_owed_to_a_server_that_does_not_read_are_limited()
    {
        await using var run = new TransportRun(_clock) { Limits = RemoteLimits.Default with { MaxPendingReplies = 8 } };
        await run.LogInAsync();
        await run.StopWritingAsync();

        Task sending = Task.WhenAll(Enumerable.Range(0, 9).Select(_ => run.Peer.SendAsync(new byte[] { 200 })));

        // The write that is stuck has another second.
        await _clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Equal(nameof(RemoteLimits.MaxPendingReplies), breach.Limit);
        Assert.Contains("MaxPendingReplies is 8", breach.Message, StringComparison.Ordinal);
        await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    // Answers to global requests have no name, only an order. Here the transport's own question is the first, and its answer
    // stops at the transport although it says yes in another way than the one for the layer above.
    [Fact(Timeout = 30_000)]
    public async Task Each_answer_goes_to_whoever_asked()
    {
        var server = new SshServerPeerOptions { Time = _clock, Outgoing = WithoutAnswers };
        await using var run = new TransportRun(_clock, server) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
        TransportHandler handler = await run.LogInAsync();
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(
            TransportMessage.GlobalRequest("keepalive@openssh.com", wantsReply: true),
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token)
        );

        // One that wants no answer is not waited for.
        handler.Send(
            TransportMessage.GlobalRequest("no-answer@peer.test", wantsReply: false),
            TransportMessage.GlobalRequest("first@peer.test", wantsReply: true),
            TransportMessage.GlobalRequest("second@peer.test", wantsReply: true)
        );
        for (int i = 0; i < 3; i++)
        {
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        }

        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.RequestSuccess, "for the transport"));
        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.RequestSuccess, "for the first"));
        await run.Peer.SendAsync(new byte[] { SshMessage.RequestFailure });

        // Nobody asked for this one.
        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.RequestSuccess, "for nobody"));
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));

        Assert.Equal(TransportMessage.Text(SshMessage.RequestSuccess, "for the first"), await handler.ReceiveAsync());
        Assert.Equal(new byte[] { SshMessage.RequestFailure }, await handler.ReceiveAsync());
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        await run.EndAsync();
    }

    // A server that knows no global requests names the packet that it does not understand. For whoever asked that is a no.
    [Fact(Timeout = 30_000)]
    public async Task An_UNIMPLEMENTED_for_a_request_is_its_refusal()
    {
        var server = new SshServerPeerOptions { Time = _clock, Outgoing = WithoutAnswers };
        await using var run = new TransportRun(_clock, server) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
        TransportHandler handler = await run.LogInAsync();
        await TransportRun.UntilAsync(() => _clock.Armed == 1);

        // SERVICE_REQUEST was packet 0 under these keys and the login packet 1.
        _clock.Advance(TimeSpan.FromSeconds(30));
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        handler.Send(TransportMessage.GlobalRequest("first@peer.test", wantsReply: true));
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        await run.Peer.SendAsync(TransportMessage.Number(SshMessage.Unimplemented, 1));
        await run.Peer.SendAsync(TransportMessage.Number(SshMessage.Unimplemented, 2));
        await run.Peer.SendAsync(TransportMessage.Number(SshMessage.Unimplemented, 3));
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));

        Assert.Equal(new byte[] { SshMessage.RequestFailure }, await handler.ReceiveAsync());
        await handler.ReceiveAsync(SshMessage.GlobalRequest);

        // Both notes are gone, so an answer now is for nobody.
        await run.Peer.SendAsync(new byte[] { SshMessage.RequestSuccess });
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        await run.EndAsync();
    }

    // It says which packet it means, and may mean one that was no request, or one that was refused before. SERVICE_REQUEST was
    // packet 0 under these keys and the login packet 1.
    [Fact(Timeout = 30_000)]
    public async Task An_UNIMPLEMENTED_refuses_the_packet_that_it_names()
    {
        var server = new SshServerPeerOptions { Time = _clock, Outgoing = WithoutAnswers };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        handler.Send(
            TransportMessage.GlobalRequest("first@peer.test", wantsReply: true),
            TransportMessage.GlobalRequest("second@peer.test", wantsReply: true)
        );
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);

        foreach (uint packet in (uint[])[1, 3, 3])
        {
            await run.Peer.SendAsync(TransportMessage.Number(SshMessage.Unimplemented, packet));
        }

        await run.Peer.SendAsync(TransportMessage.Text(SshMessage.RequestSuccess, "for the first"));
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));

        Assert.Equal(new byte[] { SshMessage.RequestFailure }, await handler.ReceiveAsync());
        Assert.Equal(TransportMessage.Text(SshMessage.RequestSuccess, "for the first"), await handler.ReceiveAsync());
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        await run.EndAsync();
    }

    // RFC 4253 section 11.1, and the codes of RFC 4250 section 4.2.2. A code says whether the same attempt can succeed later: 2
    // is what sshd sends after too many failed logins, 11 and 12 pass.
    [Theory(Timeout = 30_000)]
    [InlineData(1u, false)]
    [InlineData(2u, false)]
    [InlineData(3u, false)]
    [InlineData(4u, true)]
    [InlineData(5u, false)]
    [InlineData(6u, true)]
    [InlineData(7u, false)]
    [InlineData(8u, false)]
    [InlineData(9u, false)]
    [InlineData(10u, true)]
    [InlineData(11u, true)]
    [InlineData(12u, true)]
    [InlineData(13u, false)]
    [InlineData(14u, false)]
    [InlineData(15u, false)]
    [InlineData(16u, true)]
    [InlineData(0xFFFF_FFFEu, true)]
    public async Task The_servers_goodbye_comes_out_with_its_code_and_its_text(uint code, bool isTransient)
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();

        await run.Peer.DisconnectAsync(code, "Too many\r\nfailures \u001b[31m");

        RemoteConnectionException goodbye = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.Equal(unchecked((int)code), goodbye.DisconnectCode);
        Assert.Equal("Too many\\r\\nfailures \\u001B[31m", goodbye.DisconnectMessage);
        Assert.Contains(goodbye.DisconnectMessage!, goodbye.Message, StringComparison.Ordinal);
        Assert.Contains(code.ToString(CultureInfo.InvariantCulture), goodbye.Message, StringComparison.Ordinal);
        Assert.Equal(isTransient, goodbye.IsTransient);
        Assert.Null(goodbye.Phase);
        Assert.Equal(TransportRun.Endpoint, goodbye.Endpoint);
        Assert.Same(goodbye, await handler.Closed);
    }

    // Some servers leave the language tag out, and others add something of their own. The reason must not be lost for that.
    [Theory(Timeout = 30_000)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 0, 0, 0, 1, 2, 3 })]
    [InlineData(new byte[] { 0, 0, 0, 99 })]
    public async Task Nothing_behind_the_text_of_a_goodbye_is_read(byte[] rest)
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        byte[] payload = new byte[9];
        payload[0] = SshMessage.Disconnect;
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(1), 2);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(5), 3);

        await run.Peer.SendAsync((byte[])[.. payload, .. "bye"u8, .. rest]);

        RemoteConnectionException goodbye = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.Equal(2, goodbye.DisconnectCode);
        Assert.Equal("bye", goodbye.DisconnectMessage);
    }

    // The way to a connection is one of the places where a server says goodbye, and there the exception names the phase.
    [Fact(Timeout = 30_000)]
    public async Task A_goodbye_during_the_connect_names_the_phase()
    {
        byte[] goodbye = [SshMessage.Disconnect, 0, 0, 0, 12, 0, 0, 0, 4, .. "full"u8];
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload => payload.Span[0] == SshMessage.KexReply ? [goodbye] : [payload],
        };
        await using var run = new TransportRun(_clock, server);

        RemoteConnectionException full = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.ConnectAsync());

        Assert.Equal(12, full.DisconnectCode);
        Assert.Equal("full", full.DisconnectMessage);
        Assert.Equal(RemotePhase.KeyExchange, full.Phase);

        // This side has nothing to say to a server that has left.
        Assert.DoesNotContain(TransportMessage.InTheClear(run.Wire.Written), static sent => sent[0] == SshMessage.Disconnect);
    }

    // The scripted server answers every request itself. Here the test does it.
    private static IReadOnlyList<ReadOnlyMemory<byte>> WithoutAnswers(ReadOnlyMemory<byte> payload) =>
        payload.Span[0] is SshMessage.RequestSuccess or SshMessage.RequestFailure ? [] : [payload];
}
