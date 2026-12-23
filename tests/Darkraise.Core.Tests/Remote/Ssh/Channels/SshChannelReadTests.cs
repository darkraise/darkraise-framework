using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// How the data of a channel reaches its reader.
public sealed class SshChannelReadTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Packets and buffers of sizes that have nothing in common, across the 32 KiB in which a channel keeps what waits.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Every_byte_is_read_once_and_in_order()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        byte[] sent = new byte[400_000];
        new Random(5).NextBytes(sent);
        int[] packets = [1, 0, 32_768, 7, 5_000, 32_767];
        int[] buffers = [1, 100_000, 3, 32_768, 40_000];

        for (int start = 0, i = 0; start < sent.Length; i++)
        {
            int length = Math.Min(packets[i % packets.Length], sent.Length - start);
            server.Send(SshMessage.ChannelData, channel.Id, sent[start..(start + length)]);
            start += length;
        }

        server.Send(SshMessage.ChannelEof, channel.Id);
        var received = new List<byte>();
        for (int i = 0; ; i++)
        {
            byte[] buffer = new byte[buffers[i % buffers.Length]];
            int length = await channel.ReadAsync(buffer, Token);
            if (length == 0)
            {
                break;
            }

            received.AddRange(buffer[..length]);
        }

        Assert.Equal(sent, received.ToArray());
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task One_read_takes_what_is_there_and_no_more_than_64_KiB()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        for (int i = 0; i < 5; i++)
        {
            server.Send(SshMessage.ChannelData, channel.Id, new byte[20_000]);
        }

        await server.SettleAsync(probe);
        byte[] buffer = new byte[200_000];

        Assert.Equal(65_536, await channel.ReadAsync(buffer, Token));
        Assert.Equal(100_000 - 65_536, await channel.ReadAsync(buffer, Token));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_read_that_waits_ends_with_the_next_data()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        byte[] buffer = new byte[3];

        Task<int> first = channel.ReadAsync(buffer, Token).AsTask();
        Assert.False(first.IsCompleted);
        server.Send(SshMessage.ChannelData, channel.Id, "ab"u8.ToArray());
        Assert.Equal(2, await first);
        Assert.Equal("ab"u8, buffer.AsSpan(0, 2));

        // It gets as much as it asked for, and the rest is there at once for the next one.
        Task<int> second = channel.ReadAsync(buffer, Token).AsTask();
        server.Send(SshMessage.ChannelData, channel.Id, "cdefg"u8.ToArray());
        Assert.Equal(3, await second);
        Assert.Equal("cde"u8, buffer);
        Task<int> third = channel.ReadAsync(buffer, Token).AsTask();
        Assert.True(third.IsCompletedSuccessfully);
        Assert.Equal(2, await third);
        Assert.Equal("fg"u8, buffer.AsSpan(0, 2));
    }

    // A read that ends with 0 says that the data has ended.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_empty_packet_wakes_nobody()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        Task<int> read = channel.ReadAsync(new byte[8], Token).AsTask();
        Task<int> readError = channel.ReadErrorAsync(new byte[8], Token).AsTask();

        server.Send(SshMessage.ChannelData, channel.Id, Array.Empty<byte>());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, Array.Empty<byte>());
        await server.SettleAsync(probe);

        Assert.False(read.IsCompleted);
        Assert.False(readError.IsCompleted);
        server.Send(SshMessage.ChannelData, channel.Id, "abc"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, "de"u8.ToArray());
        Assert.Equal(3, await read);
        Assert.Equal(2, await readError);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task An_empty_buffer_reads_0_at_once_and_a_second_read_is_refused()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        Task<int> read = channel.ReadAsync(new byte[8], Token).AsTask();

        Assert.Equal(0, await channel.ReadAsync(Memory<byte>.Empty, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.ReadAsync(new byte[8], Token).AsTask());

        // The error output has a reader of its own, and the first read goes on.
        Task<int> readError = channel.ReadErrorAsync(new byte[8], Token).AsTask();
        Assert.False(read.IsCompleted);
        server.Send(SshMessage.ChannelData, channel.Id, "abc"u8.ToArray());
        Assert.Equal(3, await read);
        Assert.False(readError.IsCompleted);
        Assert.Equal(0, await channel.ReadErrorAsync(Memory<byte>.Empty, Token));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_read_that_is_cancelled_has_taken_nothing()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        using var cancel = new CancellationTokenSource();
        byte[] buffer = new byte[8];

        Task<int> read = channel.ReadAsync(buffer, cancel.Token).AsTask();
        await cancel.CancelAsync();
        OperationCanceledException waiting = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(cancel.Token, waiting.CancellationToken);

        server.Send(SshMessage.ChannelData, channel.Id, "abc"u8.ToArray());
        await server.SettleAsync(probe);
        Assert.Equal(new byte[8], buffer);

        // With its data there, too, a read whose token has fired gives none of it away.
        OperationCanceledException late = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            channel.ReadAsync(buffer, cancel.Token).AsTask()
        );
        Assert.Equal(cancel.Token, late.CancellationToken);
        Assert.Equal(3, await channel.ReadAsync(buffer, Token));
        Assert.Equal("abc"u8, buffer.AsSpan(0, 3));
    }

    // A result that is taken twice, or too early, is its caller's mistake. It must not end the read that waits by then, and
    // neither must the token of a read that is over.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_read_that_waits_has_nothing_to_do_with_the_one_before()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        using var cancel = new CancellationTokenSource();
        byte[] buffer = new byte[8];
        ValueTask<int> first = channel.ReadAsync(buffer, cancel.Token);
        server.Send(SshMessage.ChannelData, channel.Id, "one"u8.ToArray());
        Assert.Equal(3, await first);

        ValueTask<int> second = channel.ReadAsync(buffer, Token);
        Assert.Throws<InvalidOperationException>(() => first.Result);
        Assert.Throws<InvalidOperationException>(() => second.Result);
        await cancel.CancelAsync();

        server.Send(SshMessage.ChannelData, channel.Id, "three"u8.ToArray());
        Assert.Equal(5, await second);
    }

    // The source behind a waiting read is used again. A token whose callback comes late must not reach the next read.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_token_of_one_read_never_ends_another_one()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        byte[] one = new byte[1];
        int sent = 0;
        int read = 0;
        for (int i = 0; i < 400; i++)
        {
            using var cancel = new CancellationTokenSource();
            Task<int> first = channel.ReadAsync(one, cancel.Token).AsTask();
            Task firing = Task.Run(cancel.Cancel, Token);
            server.Send(SshMessage.ChannelData, channel.Id, "."u8.ToArray());
            try
            {
                read += await first;
            }
            catch (OperationCanceledException)
            {
                // The token was faster than the data, which the next read finds.
            }

            // This one has no token at all. If the first one has got its byte it waits, while the callback may still run.
            Task<int> second = channel.ReadAsync(one, CancellationToken.None).AsTask();
            server.Send(SshMessage.ChannelData, channel.Id, "."u8.ToArray());
            sent += 2;
            read += await second;
            while (read < sent)
            {
                read += await channel.ReadAsync(one, CancellationToken.None);
            }

            await firing;
        }

        Assert.Equal(800, read);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_data_and_the_error_output_are_read_apart()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Separate);
        byte[] buffer = new byte[16];

        // RFC 4254 defines one type of extended data, and no other one is taken for it.
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 2, "nobody's"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, "error"u8.ToArray());
        server.Send(SshMessage.ChannelData, channel.Id, "output"u8.ToArray());

        Assert.Equal(6, await channel.ReadAsync(buffer, Token));
        Assert.Equal("output"u8, buffer.AsSpan(0, 6));
        Assert.Equal(5, await channel.ReadErrorAsync(buffer, Token));
        Assert.Equal("error"u8, buffer.AsSpan(0, 5));
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_merged_error_output_stands_in_the_data_where_it_came()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Merge);
        SshChannel probe = await server.OpenAsync();
        byte[] buffer = new byte[16];

        server.Send(SshMessage.ChannelData, channel.Id, "a"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, "b"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 2, "x"u8.ToArray());
        server.Send(SshMessage.ChannelData, channel.Id, "c"u8.ToArray());
        await server.SettleAsync(probe);

        Assert.Equal(3, await channel.ReadAsync(buffer, Token));
        Assert.Equal("abc"u8, buffer.AsSpan(0, 3));
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.ReadErrorAsync(buffer, Token).AsTask());
    }

    // A server that logs to the error output of a subsystem would stop it for good if those bytes stayed in the window.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(1)]
    [InlineData(7)]
    public async Task Output_that_nobody_reads_never_stops_the_data(int type)
    {
        const int Total = 5 * 1024 * 1024;
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Discard);
        byte[] log = new byte[ChannelServer.Packet];
        byte[] data = [1, 2, 3];
        byte[] buffer = new byte[16];
        long window = ChannelServer.Window;

        for (int sent = 0; sent < Total; sent += log.Length)
        {
            // The server keeps to its window, so it needs to hear in time that the bytes were taken.
            while (window < log.Length + data.Length)
            {
                window += ChannelServer.AdjustmentOf(await server.ReceiveAsync(), channel.Id);
            }

            server.Send(SshMessage.ChannelExtendedData, channel.Id, type, log);
            server.Send(SshMessage.ChannelData, channel.Id, data);
            window -= log.Length + data.Length;
            Assert.Equal(3, await channel.ReadAsync(buffer, Token));
        }

        Assert.False(server.Link.Closed.IsCompleted);
    }
}
