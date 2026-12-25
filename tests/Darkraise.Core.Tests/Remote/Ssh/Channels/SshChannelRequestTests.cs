using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// Requests in both directions, of a channel and of the whole connection. An answer carries no name, so it belongs to the oldest
// request on the wire that wants one.
public sealed class SshChannelRequestTests
{
    private static readonly byte[] NoData = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Requests_leave_in_the_order_of_the_calls_and_each_gets_its_own_answer()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();

        Task<bool> terminal = channel.RequestAsync("pty-req", new byte[] { 1, 2 }, Token);
        Task size = channel.NotifyAsync("window-change", new byte[] { 3 }, Token).AsTask();
        Task<bool> variable = channel.RequestAsync("env", NoData, Token);
        Task<bool> shell = channel.RequestAsync("shell", NoData, Token);

        await server.ExpectAsync(
            "REQUEST 1000 pty-req True +0102",
            "REQUEST 1000 window-change False +03",
            "REQUEST 1000 env True",
            "REQUEST 1000 shell True"
        );
        await size;
        Assert.False(terminal.IsCompleted);
        server.Send(SshMessage.ChannelSuccess, channel.Id);
        server.Send(SshMessage.ChannelFailure, channel.Id);
        server.Send(SshMessage.ChannelSuccess, channel.Id);
        Assert.True(await terminal);
        Assert.False(await variable);
        Assert.True(await shell);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_a_request_carries_is_copied_by_the_call()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        server.Link.HoldsSends = true;
        byte[] extra = [1, 2, 3];

        Task<bool> request = channel.RequestAsync("a", extra, Token);
        Task<ReadOnlyMemory<byte>?> global = server.Client.RequestAsync("b", extra, Token);
        extra.AsSpan().Fill(0xEE);
        server.Link.HoldsSends = false;

        await server.ExpectAsync("GLOBAL b True +010203", "REQUEST 1000 a True +010203");
        Assert.False(request.IsCompleted);
        Assert.False(global.IsCompleted);
    }

    // The most that RFC 4253 section 6.1 lets a side send. One byte more would never fit a packet and would wait for ever.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_message_that_no_packet_can_hold_is_refused_by_the_call()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();

        // In front of the data stand the number, the channel, the type "a" and whether a reply is wanted.
        const int Longest = 32_768 - (1 + 4 + 5 + 1);
        await Assert.ThrowsAsync<ArgumentException>(() => channel.RequestAsync("a", new byte[Longest + 1], Token));
        await Assert.ThrowsAsync<ArgumentException>(() => channel.NotifyAsync("a", new byte[Longest + 1], Token).AsTask());
        await Assert.ThrowsAsync<ArgumentException>(() => channel.RequestAsync(new string('a', 40_000), NoData, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => server.Client.RequestAsync("a", new byte[Longest + 5], Token));
        Assert.Empty(await server.FlushAsync(probe));

        await channel.NotifyAsync("a", new byte[Longest], Token);
        Assert.Equal(32_768, (await server.ReceiveAsync()).Length);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_request_cancelled_before_it_left_is_not_sent()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        using var cancel = new CancellationTokenSource();

        Task<bool> request = channel.RequestAsync("never", NoData, cancel.Token);
        Task note = channel.NotifyAsync("never", NoData, cancel.Token).AsTask();
        Task<ReadOnlyMemory<byte>?> global = server.Client.RequestAsync("never", NoData, cancel.Token);
        Task<bool> next = channel.RequestAsync("next", NoData, Token);
        await cancel.CancelAsync();
        foreach (Task cancelled in new[] { request, note, global })
        {
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            Assert.Equal(cancel.Token, error.CancellationToken);
        }

        // Nor is one whose token had fired before the call.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => channel.RequestAsync("never", NoData, cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.Client.RequestAsync("never", NoData, cancel.Token));
        server.Link.HoldsSends = false;

        Assert.Equal(new[] { "REQUEST 1000 next True" }, await server.FlushAsync(probe));
        server.Send(SshMessage.ChannelSuccess, channel.Id);
        Assert.True(await next);
    }

    // Its answer still comes, and must not be taken for the next one's.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_request_cancelled_after_it_left_keeps_its_place()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        using var cancel = new CancellationTokenSource();

        Task<bool> first = channel.RequestAsync("first", NoData, cancel.Token);
        Task<bool> second = channel.RequestAsync("second", NoData, Token);
        await server.ExpectAsync("REQUEST 1000 first True", "REQUEST 1000 second True");
        Task<ReadOnlyMemory<byte>?> firstGlobal = server.Client.RequestAsync("first", NoData, cancel.Token);
        Task<ReadOnlyMemory<byte>?> secondGlobal = server.Client.RequestAsync("second", NoData, Token);
        await server.ExpectAsync("GLOBAL first True", "GLOBAL second True");
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstGlobal);

        server.Send(SshMessage.ChannelSuccess, channel.Id);
        server.Send(SshMessage.ChannelFailure, channel.Id);
        server.Link.Deliver([SshMessage.RequestSuccess, 1]);
        server.Link.Deliver([SshMessage.RequestSuccess, 2]);

        Assert.False(await second);
        Assert.Equal(2, Assert.Single((await secondGlobal)!.Value.ToArray()));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_global_request_returns_what_the_server_adds_and_null_when_it_refuses()
    {
        await using var server = new ChannelServer();

        Task<ReadOnlyMemory<byte>?> port = server.Client.RequestAsync("tcpip-forward", new byte[] { 9 }, Token);
        Task<ReadOnlyMemory<byte>?> refused = server.Client.RequestAsync("refused", NoData, Token);
        Task<ReadOnlyMemory<byte>?> plain = server.Client.RequestAsync("plain", NoData, Token);
        await server.ExpectAsync("GLOBAL tcpip-forward True +09", "GLOBAL refused True", "GLOBAL plain True");
        server.Link.Deliver([SshMessage.RequestSuccess, 0, 0, 0x1F, 0x90]);
        server.Send(SshMessage.RequestFailure);
        server.Send(SshMessage.RequestSuccess);

        Assert.Equal(new byte[] { 0, 0, 0x1F, 0x90 }, (await port)!.Value.ToArray());
        Assert.Null(await refused);
        ReadOnlyMemory<byte>? nothing = await plain;
        Assert.True(nothing.HasValue);
        Assert.Equal(0, nothing.Value.Length);
    }

    // A server that has granted a port may open a channel for it right away. Whoever takes that channel has to know the port by
    // then, however late the caller of the request goes on.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_a_reply_is_given_to_has_seen_it_before_the_servers_next_message()
    {
        await using var server = new ChannelServer();
        SshChannel probe = await server.OpenAsync();
        List<string> seen = [];
        server.Client.HandleOffers(
            "forwarded-tcpip",
            (offer, _) =>
            {
                seen.Add("an offer");
                offer.Refuse(SshChannelOpenFailure.ConnectFailed, "");
            }
        );

        Task<ReadOnlyMemory<byte>?> port = server.Client.RequestAsync("a", NoData, Token, answer => Keep("a", answer));
        Task<ReadOnlyMemory<byte>?> refused = server.Client.RequestAsync("b", NoData, Token, answer => Keep("b", answer));
        Task<ReadOnlyMemory<byte>?> plain = server.Client.RequestAsync("c", NoData, Token, answer => Keep("c", answer));
        await server.ExpectAsync("GLOBAL a True", "GLOBAL b True", "GLOBAL c True");
        server.Link.Deliver([SshMessage.RequestSuccess, 0, 0, 0x9C, 0x40]);
        server.Send(SshMessage.ChannelOpen, "forwarded-tcpip", 5, 100, 100);
        server.Send(SshMessage.RequestFailure);
        server.Send(SshMessage.ChannelOpen, "forwarded-tcpip", 6, 100, 100);
        server.Send(SshMessage.RequestSuccess);
        await server.SettleAsync(probe);

        Assert.Equal(new[] { "a 00009C40", "an offer", "b refused", "an offer", "c " }, seen);
        Assert.Equal(new byte[] { 0, 0, 0x9C, 0x40 }, (await port)!.Value.ToArray());
        Assert.Null(await refused);
        Assert.Equal(0, (await plain)!.Value.Length);

        void Keep(string name, ReadOnlyMemory<byte>? answer) =>
            seen.Add($"{name} {(answer is { } body ? Convert.ToHexString(body.Span) : "refused")}");
    }

    // The server listens by then, and only this side can tell it to stop.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_port_that_is_granted_after_its_request_was_cancelled_can_be_taken_back()
    {
        await using var server = new ChannelServer();
        using var cancel = new CancellationTokenSource();

        // tcpip-forward and its cancellation have the same two fields: the address, "localhost", and the port.
        byte[] listen = [0, 0, 0, 9, .. "localhost"u8, 0, 0, 0, 0];
        var back = new TaskCompletionSource<Task<ReadOnlyMemory<byte>?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ReadOnlyMemory<byte>?> port = server.Client.RequestAsync(
            "tcpip-forward",
            listen,
            cancel.Token,
            answer =>
            {
                if (cancel.IsCancellationRequested && answer is { } chosen)
                {
                    // Under no lock of the channels, or this would wait for ever.
                    server.PassThroughLocks();
                    byte[] stop = [.. listen[..^4], .. chosen.Span];
                    back.SetResult(server.Client.RequestAsync("cancel-tcpip-forward", stop, Token));
                }
            }
        );
        await server.ExpectAsync("GLOBAL tcpip-forward True +000000096C6F63616C686F737400000000");
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => port);

        server.Link.Deliver([SshMessage.RequestSuccess, 0, 0, 0x9C, 0x40]);

        await server.ExpectAsync("GLOBAL cancel-tcpip-forward True +000000096C6F63616C686F737400009C40");
        server.Send(SshMessage.RequestSuccess);
        Assert.NotNull(await await back.Task.WaitAsync(Token));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_request_that_gets_no_reply_gives_none()
    {
        await using var server = new ChannelServer();
        using var cancel = new CancellationTokenSource();
        int replies = 0;
        server.Link.HoldsSends = true;
        Task<ReadOnlyMemory<byte>?> never = server.Client.RequestAsync("never", NoData, cancel.Token, Count);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never);
        server.Link.HoldsSends = false;
        Task<ReadOnlyMemory<byte>?> sent = server.Client.RequestAsync("sent", NoData, Token, Count);
        await server.ExpectAsync("GLOBAL sent True");
        server.Link.HoldsSends = true;
        Task<ReadOnlyMemory<byte>?> unsent = server.Client.RequestAsync("unsent", NoData, Token, Count);

        server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
        await Assert.ThrowsAsync<RemoteConnectionException>(() => sent);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => unsent);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => server.Client.RequestAsync("late", NoData, Token, Count));

        await server.Link.DisposeAsync();
        Assert.Equal(0, Volatile.Read(ref replies));

        void Count(ReadOnlyMemory<byte>? answer) => Interlocked.Increment(ref replies);
    }

    // It is this side's own mistake, and it must show. The answer has come all the same, so nobody waits for it in vain.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_a_reply_is_given_to_may_fail_and_ends_the_connection()
    {
        await using var server = new ChannelServer();
        var mistake = new InvalidOperationException("a mistake");
        Task<ReadOnlyMemory<byte>?> request = server.Client.RequestAsync("a", NoData, Token, _ => throw mistake);
        await server.ExpectAsync("GLOBAL a True");

        server.Link.Deliver([SshMessage.RequestSuccess, 7]);

        Assert.Equal(7, Assert.Single((await request)!.Value.ToArray()));
        RemoteProtocolException end = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            server.Link.Closed.WaitAsync(Token)
        );
        Assert.Same(mistake, end.InnerException);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_answer_that_nobody_waits_for_is_dropped()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();

        server.Send(SshMessage.ChannelSuccess, channel.Id);
        server.Send(SshMessage.ChannelFailure, channel.Id);
        server.Send(SshMessage.RequestSuccess);
        server.Send(SshMessage.RequestFailure);
        await server.SettleAsync(channel);

        Task<bool> request = channel.RequestAsync("a", NoData, Token);
        Task<ReadOnlyMemory<byte>?> global = server.Client.RequestAsync("b", NoData, Token);
        await server.ReceiveAsync();
        await server.ReceiveAsync();
        Assert.False(request.IsCompleted);
        Assert.False(global.IsCompleted);
        server.Send(SshMessage.ChannelSuccess, channel.Id);
        server.Send(SshMessage.RequestFailure);
        Assert.True(await request);
        Assert.Null(await global);
    }

    // OpenSSH's server asks for keepalive@openssh.com in both ways and takes a failure for a sign of life.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_the_server_asks_for_gets_a_failure_when_it_wants_an_answer()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();

        server.Send(SshMessage.GlobalRequest, "hostkeys-00@openssh.com", false, "a key"u8.ToArray());
        server.Send(SshMessage.ChannelRequest, channel.Id, "eow@openssh.com", false);
        server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        Assert.Equal(new[] { "FAILURE 1000" }, await server.FlushAsync(probe));

        server.Send(SshMessage.GlobalRequest, "keepalive@openssh.com", true);
        await server.ExpectAsync("GLOBAL FAILURE");
        server.Send(SshMessage.GlobalRequest, "unknown@test", true, "and more"u8.ToArray());
        await server.ExpectAsync("GLOBAL FAILURE");
        Assert.Equal(0, server.Link.Unknown);
    }

    // An agent or an X11 server that nobody has offered is what a hostile server would like to reach.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("auth-agent@openssh.com")]
    [InlineData("x11")]
    [InlineData("forwarded-tcpip")]
    [InlineData("session")]
    public async Task A_channel_that_the_server_opens_is_refused(string type)
    {
        await using var server = new ChannelServer();

        server.Send(SshMessage.ChannelOpen, type, 77, 2_097_152, 32_768, "127.0.0.1", 1234);

        Assert.Equal(ChannelServer.Message(SshMessage.ChannelOpenFailure, 77, 3, "", ""), await server.ReceiveAsync());
        Assert.Equal(0, server.Client.Count);
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(83)]
    [InlineData(89)]
    [InlineData(101)]
    [InlineData(127)]
    [InlineData(53)]
    public async Task A_number_that_no_rule_names_is_not_taken(int number)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();

        server.Send((byte)number, "whatever it says");
        await server.SettleAsync(channel);

        Assert.Equal(1, server.Link.Unknown);
        Assert.False(server.Link.Closed.IsCompleted);
    }

    // The three kinds of answer count together until they are in a packet.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_server_that_asks_and_does_not_read_is_owed_a_limited_number_of_answers()
    {
        await using var server = new ChannelServer(new RemoteLimits { MaxPendingReplies = 6 });
        SshChannel channel = await server.OpenAsync();
        server.Link.HoldsSends = true;
        AskThreeTimes();
        AskThreeTimes();
        await server.SettleAsync(channel);
        server.Link.HoldsSends = false;
        await server.ExpectAsync(
            "GLOBAL FAILURE",
            "GLOBAL FAILURE",
            "REFUSE 5 3 '' ''",
            "REFUSE 5 3 '' ''",
            "FAILURE 1000",
            "FAILURE 1000"
        );

        // What has left is owed no longer.
        server.Link.HoldsSends = true;
        AskThreeTimes();
        AskThreeTimes();
        await server.SettleAsync(channel);
        Assert.False(server.Link.Closed.IsCompleted);

        server.Send(SshMessage.GlobalRequest, "keepalive@openssh.com", true);
        RemoteProtocolException breach = await server.BreachAsync();
        Assert.Equal(nameof(RemoteLimits.MaxPendingReplies), breach.Limit);

        void AskThreeTimes()
        {
            server.Send(SshMessage.GlobalRequest, "keepalive@openssh.com", true);
            server.Send(SshMessage.ChannelOpen, "x11", 5, 100, 100);
            server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        }
    }
}
