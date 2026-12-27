using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// How writes leave: in the order of the calls, cut to what the peer takes, with the EOF behind them.
public sealed class SshChannelWriteTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_write_is_cut_to_the_window_and_to_the_packets_of_the_peer()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 25, packet: 10);

        Task write = channel.WriteAsync("0123456789abcdefghijklmnopqrstuvwxyz"u8.ToArray(), Token).AsTask();
        await server.ExpectAsync("DATA 1000 0123456789", "DATA 1000 abcdefghij", "DATA 1000 klmno");
        Assert.False(write.IsCompleted);

        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 4);
        await server.ExpectAsync("DATA 1000 pqrs");
        Assert.False(write.IsCompleted);

        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await server.ExpectAsync("DATA 1000 tuvwxyz");
        await write;
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(32 * 1024, 32 * 1024)]
    [InlineData(1_000, 1_000)]
    [InlineData(64 * 1024, 32 * 1024)]
    public async Task One_packet_holds_no_more_than_this_side_says_either(int maximum, int expected)
    {
        await using var server = new ChannelServer(new RemoteLimits { MaxChannelPacketLength = maximum });
        SshChannel channel = await server.OpenAsync(packet: uint.MaxValue);

        await channel.WriteAsync(new byte[expected + 1], Token);

        await server.ExpectAsync($"DATA 1000 [{expected}]", "DATA 1000 \0");
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Writes_leave_in_the_order_of_the_calls()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 1);
        using var cancel = new CancellationTokenSource();

        // What stood behind this one is used again, by the next one alone, and its token means nobody any more.
        await channel.WriteAsync("x"u8.ToArray(), cancel.Token);
        await server.ExpectAsync("DATA 1000 x");
        Task first = channel.WriteAsync("aaa"u8.ToArray(), Token).AsTask();
        Task second = channel.WriteAsync("bbb"u8.ToArray(), Token).AsTask();
        Task third = channel.WriteAsync("ccc"u8.ToArray(), Token).AsTask();
        await cancel.CancelAsync();
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 4);

        await server.ExpectAsync("DATA 1000 aaa", "DATA 1000 b");
        await first;
        Assert.False(second.IsCompleted);
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await server.ExpectAsync("DATA 1000 bb", "DATA 1000 ccc");
        await second;
        await third;
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_empty_write_ends_at_once_and_sends_nothing()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel probe = await server.OpenAsync();

        Assert.True(channel.WriteAsync(ReadOnlyMemory<byte>.Empty, Token).AsTask().IsCompletedSuccessfully);

        Assert.Empty(await server.FlushAsync(probe));
    }

    // A terminal does not wait for its keystrokes, so nobody ever takes the results.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Writes_that_nobody_awaits_hold_up_nothing()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();

        for (int i = 0; i < 20; i++)
        {
            Forget(channel.WriteAsync("k"u8.ToArray(), Token));
        }

        await channel.WriteAsync("last"u8.ToArray(), Token);

        var received = new StringBuilder();
        while (received.Length < 24)
        {
            received.Append(ChannelServer.Describe(await server.ReceiveAsync())["DATA 1000 ".Length..]);
        }

        Assert.Equal(new string('k', 20) + "last", received.ToString());
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_a_cancelled_write_has_sent_stays_sent_and_the_rest_never_leaves()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 3);
        using var cancel = new CancellationTokenSource();

        Task write = channel.WriteAsync("0123456789"u8.ToArray(), cancel.Token).AsTask();
        await server.ExpectAsync("DATA 1000 012");
        await cancel.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        Assert.Equal(cancel.Token, error.CancellationToken);

        // A write with a token that has fired already sends nothing at all.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            channel.WriteAsync("never"u8.ToArray(), cancel.Token).AsTask()
        );
        Task next = channel.WriteAsync("ab"u8.ToArray(), Token).AsTask();
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await server.ExpectAsync("DATA 1000 ab");
        await next;
    }

    // The source behind a write is used again, and the callback of a token may still be running when the write is over.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_token_of_one_write_never_ends_another_one()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        byte[] key = [1];
        int cancelled = 0;
        for (int i = 0; i < 400; i++)
        {
            using var cancel = new CancellationTokenSource();
            Task write = channel.WriteAsync(key, cancel.Token).AsTask();
            Task firing = Task.Run(cancel.Cancel, Token);
            try
            {
                await write;
            }
            catch (OperationCanceledException)
            {
                cancelled++;
            }

            // This one has no token at all.
            await channel.WriteAsync(key, CancellationToken.None);
            await firing;
        }

        // One line for each write that has ended well, and none for one that has not.
        string[] sent = await server.FlushAsync(channel);
        Assert.Equal(800 - cancelled, sent.Length);
        Assert.All(sent, line => Assert.Equal("DATA 1000 \u0001", line));
    }

    // Sent ahead of a write that waits for the window it would cut the data off.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Eof_stands_behind_the_writes_and_ends_them()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel probe = await server.OpenAsync();

        Task write = channel.WriteAsync("last"u8.ToArray(), Token).AsTask();
        Task eof = channel.SendEofAsync(Token).AsTask();
        Assert.Empty(await server.FlushAsync(probe));
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.WriteAsync("x"u8.ToArray(), Token).AsTask());

        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await server.ExpectAsync("DATA 1000 last", "EOF 1000");
        await write;
        await eof;
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.WriteAsync("x"u8.ToArray(), Token).AsTask());

        // The other direction goes on.
        server.Send(SshMessage.ChannelData, channel.Id, "answer"u8.ToArray());
        Assert.Equal(6, await channel.ReadAsync(new byte[8], Token));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Eof_needs_no_window_and_is_sent_once()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;

        Task first = channel.SendEofAsync(Token).AsTask();
        Task second = channel.SendEofAsync(Token).AsTask();
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        server.Link.HoldsSends = false;
        await first;
        await second;

        Assert.True(channel.SendEofAsync(Token).AsTask().IsCompletedSuccessfully);
        channel.SendEof();
        Assert.Equal(new[] { "EOF 1000" }, await server.FlushAsync(probe));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_eof_that_was_cancelled_leaves_the_channel_open_for_writing()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        using var cancel = new CancellationTokenSource();

        Task eof = channel.SendEofAsync(cancel.Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => eof);
        Task write = channel.WriteAsync("more"u8.ToArray(), Token).AsTask();
        server.Link.HoldsSends = false;
        await write;

        Assert.Equal(new[] { "DATA 1000 more" }, await server.FlushAsync(probe));
    }

    // Nothing but the write waits for the window, and nobody else would ask for the EOF behind it.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Cancelling_the_write_in_front_lets_the_eof_go()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        using var cancel = new CancellationTokenSource();

        Task write = channel.WriteAsync("never"u8.ToArray(), cancel.Token).AsTask();
        Task eof = channel.SendEofAsync(Token).AsTask();
        await cancel.CancelAsync();

        await server.ExpectAsync("EOF 1000");
        await eof;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
    }

    private static void Forget(ValueTask task) => _ = task;
}
