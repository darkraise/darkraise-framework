using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// Who is next when many have something to send. The link holds the packets back until everything stands in its queue, so that
// the order in which they leave is the multiplexer's alone.
public sealed class SshChannelTurnTests
{
    private const int KiB = 1024;

    private static readonly byte[] NoData = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Channels_give_one_packet_of_data_each_in_turn()
    {
        await using var server = new ChannelServer();
        SshChannel first = await server.OpenAsync(packet: 2);
        SshChannel second = await server.OpenAsync(packet: 2);
        SshChannel third = await server.OpenAsync(packet: 2);
        server.Link.HoldsSends = true;

        Task[] writes =
        [
            first.WriteAsync("aabbccdd"u8.ToArray(), Token).AsTask(),
            second.WriteAsync("eeff"u8.ToArray(), Token).AsTask(),
            third.WriteAsync("gghhii"u8.ToArray(), Token).AsTask(),
        ];
        server.Link.HoldsSends = false;

        await server.ExpectAsync(
            "DATA 1000 aa",
            "DATA 1001 ee",
            "DATA 1002 gg",
            "DATA 1000 bb",
            "DATA 1001 ff",
            "DATA 1002 hh",
            "DATA 1000 cc",
            "DATA 1002 ii",
            "DATA 1000 dd"
        );
        await Task.WhenAll(writes);
    }

    // What the server waits for does not wait behind the data of this side, and the EOF waits for all of it.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_turn_is_all_that_is_no_data_and_then_one_packet()
    {
        await using var server = new ChannelServer();
        SshChannel first = await server.OpenAsync(packet: 2);
        SshChannel second = await server.OpenAsync(packet: 2);
        server.Link.HoldsSends = true;

        // The first one is ready before the second one, and gets more to say after that.
        Task write = first.WriteAsync("aabb"u8.ToArray(), Token).AsTask();
        Task eof = first.SendEofAsync(Token).AsTask();
        Task otherWrite = second.WriteAsync("ccdd"u8.ToArray(), Token).AsTask();
        Task<bool> request = first.RequestAsync("one", NoData, Token);
        Task note = first.NotifyAsync("two", NoData, Token).AsTask();
        for (int sent = 0; sent < 512 * KiB; sent += 32 * KiB)
        {
            server.Send(SshMessage.ChannelData, first.Id, new byte[32 * KiB]);
        }

        server.Send(SshMessage.ChannelRequest, first.Id, "keepalive@openssh.com", true);
        await server.SettleAsync(second);
        await DrainAsync(first, 512 * KiB);
        server.Link.HoldsSends = false;

        await server.ExpectAsync(
            $"ADJUST 1000 {512 * KiB}",
            "FAILURE 1000",
            "REQUEST 1000 one True",
            "REQUEST 1000 two False",
            "DATA 1000 aa",
            "DATA 1001 cc",
            "DATA 1000 bb",
            "DATA 1001 dd",
            "EOF 1000"
        );
        await Task.WhenAll(write, eof, otherWrite, note);
        Assert.False(request.IsCompleted);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_belongs_to_no_channel_leaves_first()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;

        Task write = channel.WriteAsync("data"u8.ToArray(), Token).AsTask();
        server.Send(SshMessage.ChannelOpen, "x11", 9, 100, 100);
        server.Send(SshMessage.GlobalRequest, "keepalive@openssh.com", true);
        await server.SettleAsync(probe);
        Task<ReadOnlyMemory<byte>?> global = server.Client.RequestAsync("mine", NoData, Token);
        server.Link.HoldsSends = false;

        await server.ExpectAsync("GLOBAL mine True", "GLOBAL FAILURE", "REFUSE 9 3 '' ''", "DATA 1000 data");
        await write;
        Assert.False(global.IsCompleted);
    }

    // The first in the queue has lost what it stood there for. To answer that nothing waits would leave the others waiting
    // for ever.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_channel_with_nothing_left_is_passed_over()
    {
        await using var server = new ChannelServer();
        SshChannel first = await server.OpenAsync();
        SshChannel second = await server.OpenAsync();
        server.Link.HoldsSends = true;
        using var cancel = new CancellationTokenSource();

        Task withdrawn = first.WriteAsync("never"u8.ToArray(), cancel.Token).AsTask();
        Task<SshChannel> withdrawnOpen = server.StartOpening(cancellationToken: cancel.Token);
        Task write = second.WriteAsync("data"u8.ToArray(), Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawn);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawnOpen);
        server.Link.HoldsSends = false;

        await server.ExpectAsync("DATA 1001 data");
        await write;

        // The first one still works.
        await first.WriteAsync("more"u8.ToArray(), Token);
        await server.ExpectAsync("DATA 1000 more");
    }

    // One channel sends all the time, on the other one somebody types. In each round there are two packets of the bulk to
    // send when the key is pressed, and there is more behind them.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_keystroke_waits_for_one_packet_of_a_transfer()
    {
        const int Rounds = 20;
        const int Bulk = 32 * KiB;
        await using var server = new ChannelServer();
        SshChannel transfer = await server.OpenAsync(window: 0);
        SshChannel shell = await server.OpenAsync();
        Task bulk = transfer.WriteAsync(new byte[(2 * Rounds * Bulk) + 1], Token).AsTask();

        for (int round = 0; round < Rounds; round++)
        {
            server.Link.HoldsSends = true;
            server.Send(SshMessage.ChannelWindowAdjust, transfer.Id, 2 * Bulk);
            await server.SettleAsync(shell);
            Task key = shell.WriteAsync("k"u8.ToArray(), Token).AsTask();
            server.Link.HoldsSends = false;

            await server.ExpectAsync($"DATA 1000 [{Bulk}]", "DATA 1001 k", $"DATA 1000 [{Bulk}]");
            await key;
        }

        Assert.False(bulk.IsCompleted);
        server.Send(SshMessage.ChannelWindowAdjust, transfer.Id, 1);
        await server.ExpectAsync("DATA 1000 \0");
        await bulk;
    }

    // The transfer has more to send when its packet leaves, and somebody types while that one is on its way. The link is held,
    // so the test asks for the packets in its place.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_key_pressed_while_a_packet_leaves_goes_ahead_of_the_next_one()
    {
        await using var server = new ChannelServer();
        SshChannel transfer = await server.OpenAsync(packet: 2);
        SshChannel shell = await server.OpenAsync();
        server.Link.HoldsSends = true;
        Task bulk = transfer.WriteAsync("aabbcc"u8.ToArray(), Token).AsTask();
        byte[] packet = new byte[server.Link.MaxPayloadLength];

        Assert.Equal("DATA 1000 aa", Take(server, packet));
        Task key = shell.WriteAsync("k"u8.ToArray(), Token).AsTask();
        Assert.Equal("DATA 1001 k", Take(server, packet));
        Assert.Equal("DATA 1000 bb", Take(server, packet));
        server.Link.HoldsSends = false;

        await server.ExpectAsync("DATA 1000 cc");
        await Task.WhenAll(bulk, key);
    }

    // One comes between two packets of a transfer, the other one into the middle of a turn. Nobody loses his place by it, and
    // nobody gets a second one.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_message_of_no_channel_takes_nobodys_turn()
    {
        await using var server = new ChannelServer();
        SshChannel transfer = await server.OpenAsync(packet: 2);
        SshChannel shell = await server.OpenAsync();
        server.Link.HoldsSends = true;
        byte[] packet = new byte[server.Link.MaxPayloadLength];

        Task bulk = transfer.WriteAsync("aabbccdd"u8.ToArray(), Token).AsTask();
        Assert.Equal("DATA 1000 aa", Take(server, packet));
        _ = server.Client.RequestAsync("one", NoData, Token);
        Assert.Equal("GLOBAL one True", Take(server, packet));

        Task note = shell.NotifyAsync("note", NoData, Token).AsTask();
        Task key = shell.WriteAsync("k"u8.ToArray(), Token).AsTask();
        Assert.Equal("DATA 1000 bb", Take(server, packet));
        Assert.Equal("REQUEST 1001 note False", Take(server, packet));
        _ = server.Client.RequestAsync("two", NoData, Token);
        Assert.Equal("GLOBAL two True", Take(server, packet));
        Assert.Equal("DATA 1001 k", Take(server, packet));

        Task next = shell.WriteAsync("l"u8.ToArray(), Token).AsTask();
        Assert.Equal("DATA 1000 cc", Take(server, packet));
        Assert.Equal("DATA 1001 l", Take(server, packet));
        server.Link.HoldsSends = false;

        await server.ExpectAsync("DATA 1000 dd");
        await Task.WhenAll(bulk, note, key, next);
    }

    // A server counts a channel until it has the CLOSE of this side, so that one leaves ahead of whatever is opened next. The
    // channel still had more to send when its last packet left, which puts it behind all that become ready meanwhile.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_is_opened_after_the_end_of_a_channel_leaves_behind_its_close(bool byServer)
    {
        await using var server = new ChannelServer();
        SshChannel transfer = await server.OpenAsync(packet: 2);
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        Task bulk = transfer.WriteAsync("aabbcc"u8.ToArray(), Token).AsTask();
        Assert.Equal("DATA 1000 aa", Take(server, new byte[server.Link.MaxPayloadLength]));

        if (byServer)
        {
            server.Send(SshMessage.ChannelRequest, transfer.Id, "keepalive@openssh.com", true);
            server.Send(SshMessage.ChannelClose, transfer.Id);
            await transfer.Completion;
        }
        else
        {
            await transfer.DisposeAsync();
        }

        _ = server.StartOpening();
        server.Link.HoldsSends = false;

        string open = $"OPEN session 2 {RemoteLimits.Default.InitialChannelWindow} {RemoteLimits.Default.MaxChannelPacketLength}";
        string[] expected = byServer ? ["FAILURE 1000", "CLOSE 1000", open] : ["CLOSE 1000", open];
        Assert.Equal(expected, await server.FlushAsync(probe));
        await bulk.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private static string Take(ChannelServer server, byte[] packet) =>
        ChannelServer.Describe(packet[..server.Client.TakePacket(packet)]);

    private static async Task DrainAsync(SshChannel channel, int length)
    {
        byte[] buffer = new byte[64 * KiB];
        while (length > 0)
        {
            length -= await channel.ReadAsync(buffer, Token);
        }

        Assert.Equal(0, length);
    }
}
