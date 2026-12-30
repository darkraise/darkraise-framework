using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// How a channel ends, and what those see who wait on it then or come later. A wait that nobody ends is the worst that can
// happen here: a terminal whose tab is closed waits in a read.
public sealed class SshChannelEndTests
{
    private static readonly byte[] NoData = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_servers_eof_ends_the_reads_and_nothing_else()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel drained = await server.OpenAsync();
        Task<int> read = channel.ReadAsync(new byte[8], Token).AsTask();
        Task<int> readError = channel.ReadErrorAsync(new byte[8], Token).AsTask();
        Task<bool> request = channel.RequestAsync("a", NoData, Token);
        Task write = channel.WriteAsync("more"u8.ToArray(), Token).AsTask();
        await server.ExpectAsync("REQUEST 1000 a True");
        server.Send(SshMessage.ChannelData, drained.Id, "last"u8.ToArray());

        server.Send(SshMessage.ChannelEof, channel.Id);
        server.Send(SshMessage.ChannelEof, drained.Id);

        Assert.Equal(0, await read);
        Assert.Equal(0, await readError);
        Assert.Equal(0, await channel.ReadAsync(new byte[8], Token));
        Assert.Equal(4, await drained.ReadAsync(new byte[8], Token));
        Assert.Equal(0, await drained.ReadAsync(new byte[8], Token));
        Assert.Equal(0, await drained.ReadErrorAsync(new byte[8], Token));

        // This side may still speak, and the server may still answer. What waited for that when the EOF came still does.
        server.Send(SshMessage.ChannelSuccess, channel.Id);
        Assert.True(await request);
        Assert.False(write.IsCompleted);
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await write;
        await channel.WriteAsync("and more"u8.ToArray(), Token);
        await server.ExpectAsync("DATA 1000 more", "DATA 1000 and more");
        Assert.False(channel.Completion.IsCompleted);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_servers_close_ends_all_that_waits_and_is_answered_once()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel probe = await server.OpenAsync();
        Task<int> read = channel.ReadAsync(new byte[8], Token).AsTask();
        Task<int> readError = channel.ReadErrorAsync(new byte[8], Token).AsTask();
        Task<bool> answered = channel.RequestAsync("sent", NoData, Token);
        await server.ExpectAsync("REQUEST 1000 sent True");
        server.Link.HoldsSends = true;
        Task[] sends =
        [
            answered,
            channel.WriteAsync("waits for the window"u8.ToArray(), Token).AsTask(),
            channel.SendEofAsync(Token).AsTask(),
            channel.RequestAsync("not sent", NoData, Token),
            channel.NotifyAsync("not sent", NoData, Token).AsTask(),
        ];

        server.Send(SshMessage.ChannelClose, channel.Id);

        Assert.Equal(0, await read);
        Assert.Equal(0, await readError);
        foreach (Task send in sends)
        {
            await AssertClosedAsync(server, () => send);
        }

        Assert.Equal(default, await channel.Completion);
        Assert.Equal(0, await channel.ReadAsync(new byte[8], Token));
        await AssertClosedAsync(server, () => channel.WriteAsync("x"u8.ToArray(), Token).AsTask());
        await AssertClosedAsync(server, () => channel.WriteAsync(NoData, Token).AsTask());
        await AssertClosedAsync(server, () => channel.SendEofAsync(Token).AsTask());
        await AssertClosedAsync(server, () => channel.RequestAsync("late", NoData, Token));
        await AssertClosedAsync(server, () => channel.NotifyAsync("late", NoData, Token).AsTask());

        // Nothing of all that has left, and closing it again says nothing more.
        await channel.DisposeAsync();
        server.Link.HoldsSends = false;
        Assert.Equal(new[] { "CLOSE 1000" }, await server.FlushAsync(probe));
        Assert.Equal(1, server.Client.Count);
    }

    // The answers that were owed before leave in front of the CLOSE, and what the channel has received can still be read.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_was_received_before_the_servers_close_can_still_be_read()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        byte[] data = new byte[1_500_000];
        new Random(3).NextBytes(data);
        for (int start = 0; start < data.Length; start += 30_000)
        {
            server.Send(SshMessage.ChannelData, channel.Id, data[start..(start + 30_000)]);
        }

        server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        server.Send(SshMessage.ChannelClose, channel.Id);
        await channel.Completion;

        // The CLOSE of this side has not left yet, but the window goes to nobody any more: once the CLOSE has left, an
        // adjustment would end the connection to a Dropbear.
        var read = new List<byte>();
        byte[] buffer = new byte[50_000];
        int length;
        while ((length = await channel.ReadAsync(buffer, Token)) > 0)
        {
            read.AddRange(buffer.AsSpan(0, length));
        }

        Assert.Equal(data, read.ToArray());
        server.Link.HoldsSends = false;
        Assert.Equal(new[] { "FAILURE 1000", "CLOSE 1000" }, await server.FlushAsync(probe));
    }

    // Also when the peer has only ended its data, nothing it could send with a larger window is wanted: neither for what was
    // read before and could not be said yet, nor for what is read from there on, nor for what its reader leaves behind.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Behind_the_servers_eof_no_window_is_given_back()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        for (int i = 0; i < 60; i++)
        {
            server.Send(SshMessage.ChannelData, channel.Id, new byte[ChannelServer.Packet]);
        }

        await server.SettleAsync(probe);
        await ReadOneThirdAsync();
        server.Send(SshMessage.ChannelEof, channel.Id);
        await server.SettleAsync(probe);
        await ReadOneThirdAsync();
        channel.StopReading(errors: false);

        server.Link.HoldsSends = false;
        Assert.Empty(await server.FlushAsync(probe));

        // More than a quarter of the window.
        async Task ReadOneThirdAsync()
        {
            byte[] buffer = new byte[64 * 1024];
            for (int i = 0; i < 10; i++)
            {
                Assert.Equal(buffer.Length, await channel.ReadAsync(buffer, Token));
            }
        }
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_end_of_the_connection_ends_all_that_waits_with_its_cause(bool isLost)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel holding = await server.OpenAsync();
        Task<SshChannel> opening = server.StartOpening();
        Task<bool> answered = channel.RequestAsync("sent", NoData, Token);
        Task<ReadOnlyMemory<byte>?> global = server.Client.RequestAsync("sent", NoData, Token);
        for (int i = 0; i < 3; i++)
        {
            await server.ReceiveAsync();
        }

        server.Link.HoldsSends = true;
        Task[] waiting =
        [
            opening,
            answered,
            global,
            channel.ReadAsync(new byte[8], Token).AsTask(),
            channel.ReadErrorAsync(new byte[8], Token).AsTask(),
            channel.WriteAsync("waits for the window"u8.ToArray(), Token).AsTask(),
            channel.SendEofAsync(Token).AsTask(),
            channel.RequestAsync("not sent", NoData, Token),
            channel.NotifyAsync("not sent", NoData, Token).AsTask(),
            server.Client.RequestAsync("not sent", NoData, Token),
            server.StartOpening(),
            channel.Completion,
            holding.Completion,
        ];
        server.Send(SshMessage.ChannelData, holding.Id, "last"u8.ToArray());
        var lost = new RemoteConnectionException("The line is dead.", isTransient: true, server.Link.Endpoint);

        server.Link.End(isLost ? lost : null);

        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => waiting[0]);
        if (isLost)
        {
            Assert.Same(lost, cause);
        }
        else
        {
            // This side has ended it: that is no end of the data, and trying again would not help.
            Assert.False(cause.IsTransient);
            Assert.Equal(server.Link.Endpoint, cause.Endpoint);
        }

        foreach (Task wait in waiting)
        {
            Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => wait));
        }

        // What came before the end is read first, and then every read throws.
        Assert.Equal(4, await holding.ReadAsync(new byte[8], Token));
        Func<Task>[] late =
        [
            () => holding.ReadAsync(new byte[8], Token).AsTask(),
            () => holding.ReadAsync(new byte[8], Token).AsTask(),
            () => holding.ReadErrorAsync(new byte[8], Token).AsTask(),
            () => holding.WriteAsync("x"u8.ToArray(), Token).AsTask(),
            () => holding.SendEofAsync(Token).AsTask(),
            () => holding.RequestAsync("late", NoData, Token),
            () => holding.NotifyAsync("late", NoData, Token).AsTask(),
            () => server.Client.RequestAsync("late", NoData, Token),
            () => server.StartOpening(),
        ];
        foreach (Func<Task> call in late)
        {
            Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(call));
        }

        await holding.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => holding.ReadAsync(new byte[8], Token).AsTask());
    }

    // The one exception is thrown again and again. A program that goes on calling, and logs what it gets, must not log more each
    // time.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_cause_does_not_grow_with_the_calls_that_throw_it()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        var lost = new RemoteConnectionException("The line is dead.", isTransient: true);
        server.Link.End(lost);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => channel.Completion);
        (string Name, Func<Task> Make)[] calls =
        [
            ("a read", () => channel.ReadAsync(new byte[8], Token).AsTask()),
            ("a write", () => channel.WriteAsync("x"u8.ToArray(), Token).AsTask()),
            ("a request", () => channel.RequestAsync("late", NoData, Token)),
            ("an open", () => server.StartOpening()),
            ("a global request", () => server.Client.RequestAsync("late", NoData, Token)),
        ];

        List<string> wrong = [];
        foreach ((string name, Func<Task> make) in calls)
        {
            int few = await TraceAfterAsync(make, times: 10);
            int many = await TraceAfterAsync(make, times: 1_000);
            if (many != few)
            {
                wrong.Add($"{name}: {few} characters, then {many}");
            }
        }

        Assert.Empty(wrong);

        async Task<int> TraceAfterAsync(Func<Task> make, int times)
        {
            for (int i = 0; i < times; i++)
            {
                Assert.Same(lost, await Record.ExceptionAsync(make));
            }

            return lost.StackTrace!.Length;
        }
    }

    // Each of these faults with the cause, and perhaps nobody waits for it.
    [Fact(Timeout = ChannelServer.Limit)]
    public Task A_cause_that_nobody_asks_for_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            await using var server = new ChannelServer();
            SshChannel channel = await server.OpenAsync();
            Task[] waiting =
            [
                channel.Completion,
                channel.RequestAsync("a", NoData, Token),
                server.Client.RequestAsync("a", NoData, Token),
                server.StartOpening(),
            ];
            server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true, innerException: late));
            await server.Link.DisposeAsync();
            Assert.All(waiting, static wait => Assert.True(wait.IsFaulted));
        });

    // That there is no room for another channel is true as well, but it would send the caller to wait for some.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_open_after_the_end_says_why_although_there_is_no_room()
    {
        await using var server = new ChannelServer(new RemoteLimits { MaxChannels = 1 });
        await server.OpenAsync();
        await Assert.ThrowsAsync<SshChannelException>(() => server.StartOpening());

        server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
        await Assert.ThrowsAsync<RemoteConnectionException>(() => server.Link.Closed.WaitAsync(Token));

        await Assert.ThrowsAsync<RemoteConnectionException>(() => server.StartOpening());
    }

    // A stream that was whole stays whole, whatever becomes of the connection afterwards.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_end_that_came_before_the_connections_counts()
    {
        await using var server = new ChannelServer();
        SshChannel atEof = await server.OpenAsync();
        SshChannel closed = await server.OpenAsync();
        SshChannel disposed = await server.OpenAsync();
        foreach (SshChannel channel in new[] { atEof, closed })
        {
            server.Send(SshMessage.ChannelData, channel.Id, "all"u8.ToArray());
        }

        server.Send(SshMessage.ChannelRequest, closed.Id, "exit-status", false, 7);
        server.Send(SshMessage.ChannelEof, atEof.Id);
        server.Send(SshMessage.ChannelClose, closed.Id);
        await disposed.DisposeAsync();
        server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
        await Assert.ThrowsAsync<RemoteConnectionException>(() => server.Link.Closed.WaitAsync(Token));

        foreach (SshChannel channel in new[] { atEof, closed })
        {
            Assert.Equal(3, await channel.ReadAsync(new byte[8], Token));
            Assert.Equal(0, await channel.ReadAsync(new byte[8], Token));
        }

        await Assert.ThrowsAsync<RemoteConnectionException>(() => atEof.Completion);
        await Assert.ThrowsAsync<RemoteConnectionException>(() => atEof.WriteAsync("x"u8.ToArray(), Token).AsTask());
        Assert.Equal(new TerminalExit(ExitCode: 7), await closed.Completion);
        await AssertClosedAsync(server, () => closed.WriteAsync("x"u8.ToArray(), Token).AsTask());
        Assert.Equal(default, await disposed.Completion);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => disposed.ReadAsync(new byte[8], Token).AsTask());
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Disposing_a_channel_ends_all_that_waits_and_sends_nothing_but_the_close()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel probe = await server.OpenAsync();
        Task<bool> answered = channel.RequestAsync("sent", NoData, Token);
        await server.ExpectAsync("REQUEST 1000 sent True");
        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-signal", false, "TERM", false, "", "");
        await server.SettleAsync(probe);
        Task[] waiting =
        [
            answered,
            channel.ReadAsync(new byte[8], Token).AsTask(),
            channel.ReadErrorAsync(new byte[8], Token).AsTask(),
            channel.WriteAsync("waits for the window"u8.ToArray(), Token).AsTask(),
            channel.SendEofAsync(Token).AsTask(),
        ];

        // From another thread, as a terminal does, and twice.
        await Task.Run(async () => await channel.DisposeAsync(), Token);
        Assert.True(channel.DisposeAsync().AsTask().IsCompletedSuccessfully);

        foreach (Task wait in waiting)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => wait);
        }

        // It does not wait for the server: how the far end has ended is known as far as it was said.
        Assert.Equal(new TerminalExit(Signal: "TERM"), await channel.Completion);
        Func<Task>[] late =
        [
            () => channel.ReadAsync(new byte[8], Token).AsTask(),
            () => channel.ReadErrorAsync(new byte[8], Token).AsTask(),
            () => channel.WriteAsync("x"u8.ToArray(), Token).AsTask(),
            () => channel.SendEofAsync(Token).AsTask(),
            () => channel.RequestAsync("late", NoData, Token),
            () => channel.NotifyAsync("late", NoData, Token).AsTask(),
        ];
        foreach (Func<Task> call in late)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(call);
        }

        Assert.Equal(new[] { "CLOSE 1000" }, await server.FlushAsync(probe));
    }

    // RFC 4254 section 5.3: after its CLOSE this side names the channel no more, although the server may not know of it yet.
    // The window that was about to be given back goes to nobody either.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task After_the_close_of_this_side_nothing_is_said_of_the_channel()
    {
        await using var server = new ChannelServer(new RemoteLimits { InitialChannelWindow = 100_000 });
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        server.Send(SshMessage.ChannelData, channel.Id, new byte[30_000]);
        Assert.Equal(30_000, await channel.ReadAsync(new byte[30_000], Token));
        await channel.DisposeAsync();
        server.Link.HoldsSends = false;
        await server.ExpectAsync("CLOSE 1000");

        server.Send(SshMessage.ChannelData, channel.Id, new byte[30_000]);
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, new byte[40_000]);
        server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        server.Send(SshMessage.ChannelEof, channel.Id);
        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-status", false, 0);
        Assert.Empty(await server.FlushAsync(probe));
        server.Send(SshMessage.ChannelClose, channel.Id);
        Assert.Empty(await server.FlushAsync(probe));
        Assert.Equal(1, server.Client.Count);
        Assert.Equal(default, await channel.Completion);
    }

    // The window still holds: what comes after the CLOSE of this side is counted before it is dropped.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Data_past_the_window_of_a_closed_channel_is_a_breach()
    {
        await using var server = new ChannelServer(new RemoteLimits { InitialChannelWindow = 100_000 });
        SshChannel channel = await server.OpenAsync();
        await channel.DisposeAsync();
        await server.ExpectAsync("CLOSE 1000");

        server.Send(SshMessage.ChannelData, channel.Id, new byte[100_000]);
        server.Send(SshMessage.ChannelData, channel.Id, new byte[1]);

        await server.BreachAsync();
    }

    // Both sides close at the same time, and each takes the other's CLOSE for the answer to its own.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Closes_that_cross_are_not_answered()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        await channel.DisposeAsync();
        server.Send(SshMessage.ChannelClose, channel.Id);
        await server.SettleAsync(probe);
        server.Link.HoldsSends = false;

        Assert.Equal(new[] { "CLOSE 1000" }, await server.FlushAsync(probe));
        Assert.Equal(1, server.Client.Count);
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(0u, 0)]
    [InlineData(255u, 255)]
    [InlineData(0xC000013Au, -1073741510)]
    public async Task The_exit_status_is_known_when_the_channel_closes(uint status, int expected)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();

        server.Send(SshMessage.ChannelEof, channel.Id);
        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-status", false, status);

        // Something in the background holds the channel open, and OpenSSH's server asks on it whether this side is still there.
        server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        await server.SettleAsync(probe);
        Assert.False(channel.Completion.IsCompleted);
        server.Send(SshMessage.ChannelClose, channel.Id);

        Assert.Equal(new TerminalExit(ExitCode: expected), await channel.Completion);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_name_of_a_signal_is_the_servers_text()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();

        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-signal", false, "KILL\u009B2J", true, "core dumped", "en");
        server.Send(SshMessage.ChannelRequest, channel.Id, "keepalive@openssh.com", true);
        server.Send(SshMessage.ChannelClose, channel.Id);

        Assert.Equal(new TerminalExit(Signal: @"KILL\u009B2J"), await channel.Completion);
    }

    private static async Task AssertClosedAsync(ChannelServer server, Func<Task> call)
    {
        SshChannelException error = await Assert.ThrowsAsync<SshChannelException>(call);
        Assert.Equal(SshChannelError.Closed, error.Reason);
        Assert.False(error.IsTransient);
        Assert.Equal(server.Link.Endpoint, error.Endpoint);
        Assert.Contains("closed", error.Message, StringComparison.Ordinal);
    }
}
