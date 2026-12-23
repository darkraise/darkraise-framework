using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// A channel as the Stream that applications get.
public sealed class SshChannelStreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Each_kind_has_its_directions()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel pushing = await server.OpenAsync(SshErrorOutput.Discard, new Unused());

        (SshChannelStream Stream, bool Reads, bool Writes)[] streams =
        [
            (new SshChannelStream(channel, SshStreamKind.Input), false, true),
            (new SshChannelStream(channel, SshStreamKind.Output), true, false),
            (new SshChannelStream(channel, SshStreamKind.Error), true, false),
            (new SshChannelStream(channel, SshStreamKind.Tunnel), true, true),
            (new SshChannelStream(pushing, SshStreamKind.Output), false, false),
            (new SshChannelStream(pushing, SshStreamKind.Tunnel), false, true),
        ];
        foreach ((SshChannelStream stream, bool reads, bool writes) in streams)
        {
            Assert.Equal((reads, writes, false), (stream.CanRead, stream.CanWrite, stream.CanSeek));
            if (!reads)
            {
                await Assert.ThrowsAsync<NotSupportedException>(() => stream.ReadAsync(new byte[1], Token).AsTask());
            }

            if (!writes)
            {
                await Assert.ThrowsAsync<NotSupportedException>(() => stream.WriteAsync(new byte[1], Token).AsTask());
            }

            Assert.Throws<NotSupportedException>(() => stream.Length);
            Assert.Throws<NotSupportedException>(() => stream.Position);
            Assert.Throws<NotSupportedException>(() => stream.Position = 0);
            Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
            Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
            stream.Flush();
            await stream.FlushAsync(Token);

            // Also where the channel keeps nothing that its reader could leave behind.
            await stream.DisposeAsync();
            Assert.Equal((false, false), (stream.CanRead, stream.CanWrite));
        }
    }

    // A synchronous call that waited for the server could hold the thread that the connection needs to hear it.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Synchronous_reads_and_writes_name_the_asynchronous_ones()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        var stream = new SshChannelStream(channel, SshStreamKind.Tunnel);

        Action[] reads =
        [
            () => stream.ReadExactly(new byte[1], 0, 1),
            () => _ = stream.ReadByte(),
            () => stream.CopyTo(Stream.Null),
        ];
        foreach (Action read in reads)
        {
            NotSupportedException error = Assert.Throws<NotSupportedException>(read);
            Assert.Contains(nameof(Stream.ReadAsync), error.Message, StringComparison.Ordinal);
        }

        Action[] writes = [() => stream.Write(new byte[1], 0, 1), () => stream.Write([1]), () => stream.WriteByte(1)];
        foreach (Action write in writes)
        {
            NotSupportedException error = Assert.Throws<NotSupportedException>(write);
            Assert.Contains(nameof(Stream.WriteAsync), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Bytes_go_through_both_ways_and_a_copy_ends_with_the_data()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        var tunnel = new SshChannelStream(channel, SshStreamKind.Tunnel);
        var errors = new SshChannelStream(channel, SshStreamKind.Error);

        await tunnel.WriteAsync("there"u8.ToArray(), Token);
        Task write = tunnel.WriteAsync("[and]"u8.ToArray(), 1, 3, Token);
        await write;
        await server.ExpectAsync("DATA 1000 there", "DATA 1000 and");

        server.Send(SshMessage.ChannelData, channel.Id, "back"u8.ToArray());
        byte[] buffer = new byte[10];
        Task<int> read = tunnel.ReadAsync(buffer, 2, 8, Token);
        Assert.Equal(4, await read);
        Assert.Equal("\0\0back\0\0\0\0", Encoding.ASCII.GetString(buffer));
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, "wrong"u8.ToArray());
        server.Send(SshMessage.ChannelEof, channel.Id);
        var copy = new MemoryStream();
        await errors.CopyToAsync(copy, Token);
        Assert.Equal("wrong"u8, copy.ToArray());
        Assert.Equal(0, await tunnel.ReadAsync(buffer, Token));
    }

    // What a Stream of the module throws is the RemoteException itself, which is an IOException.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_lost_connection_leaves_the_stream_as_its_cause()
    {
        await using var server = new ChannelServer();
        var stream = new SshChannelStream(await server.OpenAsync(), SshStreamKind.Output);
        Task<int> read = stream.ReadAsync(new byte[1], Token).AsTask();
        var cause = new RemoteConnectionException("The line is dead.", isTransient: true);

        server.Link.End(cause);

        Assert.Same(cause, await Assert.ThrowsAnyAsync<IOException>(() => read));
    }

    // Dispose sets the EOF in motion. DisposeAsync also waits until it has left, behind all that was written before.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disposing_an_input_sends_eof(bool isAsync)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        var input = new SshChannelStream(channel, SshStreamKind.Input);
        Task write = input.WriteAsync("last"u8.ToArray(), Token).AsTask();

        Task disposing = Task.CompletedTask;
        if (isAsync)
        {
            disposing = input.DisposeAsync().AsTask();
            Assert.False(disposing.IsCompleted);
        }
        else
        {
            input.Dispose();
        }

        Assert.False(input.CanWrite);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => input.WriteAsync("x"u8.ToArray(), Token).AsTask());
        server.Send(SshMessage.ChannelWindowAdjust, channel.Id, 100);
        await server.ExpectAsync("DATA 1000 last", "EOF 1000");
        await write;
        await disposing;

        // The answer still comes.
        server.Send(SshMessage.ChannelData, channel.Id, "answer"u8.ToArray());
        Assert.Equal(6, await channel.ReadAsync(new byte[8], Token));
        await input.DisposeAsync();
    }

    // The far end is often faster than the one who tidies up behind it, and a disposal has nobody to tell.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("closed")]
    [InlineData("disposed")]
    [InlineData("lost")]
    public async Task Disposing_an_input_of_a_channel_that_has_ended_is_no_error(string how)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        var first = new SshChannelStream(channel, SshStreamKind.Input);
        var second = new SshChannelStream(channel, SshStreamKind.Input);
        switch (how)
        {
            case "closed":
                server.Send(SshMessage.ChannelClose, channel.Id);
                await channel.Completion;
                break;
            case "disposed":
                await channel.DisposeAsync();
                break;
            default:
                server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
                await Assert.ThrowsAsync<RemoteConnectionException>(() => channel.Completion);
                break;
        }

        await first.DisposeAsync();
        second.Dispose();
    }

    // The reader of one output has gone. The server must not have to wait for it.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disposing_an_output_drops_it_and_leaves_the_channel_open(bool isError)
    {
        const int KiB = 1024;
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();
        var output = new SshChannelStream(channel, isError ? SshStreamKind.Error : SshStreamKind.Output);
        var other = new SshChannelStream(channel, isError ? SshStreamKind.Output : SshStreamKind.Error);
        for (int i = 0; i < 20; i++)
        {
            Say(new byte[32 * KiB], isError);
        }

        // 640 KiB lie there unread, and go back to the server with the disposal.
        await server.SettleAsync(probe);
        Assert.Empty(await server.FlushAsync(probe));
        output.Dispose();
        await output.DisposeAsync();
        Assert.False(output.CanRead);
        Assert.Equal(new[] { $"ADJUST 1000 {640 * KiB}" }, await server.FlushAsync(probe));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => output.ReadAsync(new byte[1], Token).AsTask());

        // A read that was past the stream's own check when the disposal came must not wait for ever either.
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            isError ? channel.ReadErrorAsync(new byte[1], Token).AsTask() : channel.ReadAsync(new byte[1], Token).AsTask()
        );

        // So does what still arrives, and the other output works as before.
        for (int i = 0; i < 16; i++)
        {
            Say(new byte[32 * KiB], isError);
        }

        Assert.Equal(new[] { $"ADJUST 1000 {512 * KiB}" }, await server.FlushAsync(probe));
        Say("there"u8.ToArray(), !isError);
        Assert.Equal(5, await other.ReadAsync(new byte[8], Token));
        await channel.WriteAsync("still open"u8.ToArray(), Token);
        await server.ExpectAsync("DATA 1000 still open");

        void Say(byte[] data, bool asError)
        {
            if (asError)
            {
                server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, data);
            }
            else
            {
                server.Send(SshMessage.ChannelData, channel.Id, data);
            }
        }
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Disposing_an_output_ends_the_read_that_waits()
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync();
        var output = new SshChannelStream(channel, SshStreamKind.Output);
        Task<int> read = output.ReadAsync(new byte[1], Token).AsTask();
        Task<int> readError = channel.ReadErrorAsync(new byte[1], Token).AsTask();

        await output.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => read);
        Assert.False(readError.IsCompleted);
        server.Send(SshMessage.ChannelEof, channel.Id);
        Assert.Equal(0, await readError);
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disposing_a_tunnel_closes_the_channel(bool isAsync)
    {
        await using var server = new ChannelServer();
        SshChannel channel = await server.OpenAsync(window: 0);
        var tunnel = new SshChannelStream(channel, SshStreamKind.Tunnel);
        Task<int> read = tunnel.ReadAsync(new byte[1], Token).AsTask();
        Task write = tunnel.WriteAsync("waits"u8.ToArray(), Token).AsTask();

        if (isAsync)
        {
            await tunnel.DisposeAsync();
        }
        else
        {
            tunnel.Dispose();
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => read);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => write);
        await server.ExpectAsync("CLOSE 1000");
        Assert.Equal(default, await channel.Completion);
    }

    private sealed class Unused : IRemoteByteSink
    {
        public void OnData(ReadOnlySpan<byte> data) { }

        public void OnEnd(RemoteException? cause) { }
    }
}
