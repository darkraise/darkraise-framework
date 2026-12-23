using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// A channel that pushes its data to a sink instead of keeping it for a reader. The sink runs on the receiving loop, so what
// it may do there is as much a part of the promise as what it gets.
public sealed class SshChannelSinkTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_sink_gets_each_packet_and_then_the_end()
    {
        await using var server = new ChannelServer();
        var sink = new RecordingSink { Meanwhile = server.PassThroughLocks };
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Merge, sink);

        server.Send(SshMessage.ChannelData, channel.Id, "one"u8.ToArray());
        server.Send(SshMessage.ChannelData, channel.Id, "");
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 1, "two"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, channel.Id, 2, "nobody's"u8.ToArray());
        server.Send(SshMessage.ChannelData, channel.Id, "three"u8.ToArray());
        server.Send(SshMessage.ChannelEof, channel.Id);
        server.Send(SshMessage.ChannelClose, channel.Id);
        await channel.Completion.WaitAsync(Token);

        Assert.Equal(new[] { "one", "two", "three", "end" }, sink.Lines);
        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.ReadAsync(new byte[8], Token).AsTask());
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task The_error_output_beside_a_sink_can_be_read_or_dropped()
    {
        await using var server = new ChannelServer();
        var sink = new RecordingSink();
        SshChannel apart = await server.OpenAsync(SshErrorOutput.Separate, sink);
        SshChannel dropped = await server.OpenAsync(SshErrorOutput.Discard, sink);

        server.Send(SshMessage.ChannelExtendedData, dropped.Id, 1, "never"u8.ToArray());
        server.Send(SshMessage.ChannelExtendedData, apart.Id, 1, "error"u8.ToArray());

        Assert.Equal(5, await apart.ReadErrorAsync(new byte[8], Token));
        Assert.Empty(sink.Lines);
    }

    // The connection may end in every way that a channel's can, and a sink hears of it once.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("close", "end")]
    [InlineData("lost", "The line is dead.")]
    [InlineData("eof, then lost", "end")]
    [InlineData("disposed, then close", "")]
    [InlineData("disposed, then lost", "")]
    public async Task The_end_comes_once_and_never_after_the_channel_was_disposed(string how, string expected)
    {
        await using var server = new ChannelServer();
        var sink = new RecordingSink { Meanwhile = server.PassThroughLocks };
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Discard, sink);

        foreach (string step in how.Split(", then "))
        {
            switch (step)
            {
                case "eof":
                    server.Send(SshMessage.ChannelEof, channel.Id);
                    break;
                case "close":
                    // This side's own CLOSE does not leave any more, so the connection ends with the channel still there.
                    server.Link.HoldsSends = true;
                    server.Send(SshMessage.ChannelData, channel.Id, "");
                    server.Send(SshMessage.ChannelClose, channel.Id);
                    break;
                case "disposed":
                    await channel.DisposeAsync();
                    server.Send(SshMessage.ChannelData, channel.Id, "late"u8.ToArray());
                    break;
                default:
                    server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
                    break;
            }
        }

        server.Link.End(null);
        await server.Link.Closed.WaitAsync(Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        Assert.Equal(expected.Length == 0 ? [] : new[] { expected }, sink.Lines);
    }

    // Nobody hears of the end before this side's CLOSE is in the queue. The sink is the first one, and opens the next channel at
    // once.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task What_a_sink_opens_at_the_end_leaves_behind_the_close()
    {
        await using var server = new ChannelServer();
        var sink = new RecordingSink { Meanwhile = () => _ = server.StartOpening() };
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Discard, sink);
        server.Link.HoldsSends = true;

        server.Send(SshMessage.ChannelClose, channel.Id);
        await channel.Completion;
        server.Link.HoldsSends = false;

        string open = $"OPEN session 1 {RemoteLimits.Default.InitialChannelWindow} {RemoteLimits.Default.MaxChannelPacketLength}";
        await server.ExpectAsync("CLOSE 1000", open);
    }

    // Null would say that the server has ended the data, and silence that there is more to come. A read that waits on another
    // channel is told the same.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_sink_hears_that_this_side_has_closed_the_connection()
    {
        await using var server = new ChannelServer();
        var sink = new RecordingSink();
        await server.OpenAsync(SshErrorOutput.Discard, sink);
        SshChannel other = await server.OpenAsync();
        Task<int> read = other.ReadAsync(new byte[8], Token).AsTask();

        await server.Link.DisposeAsync();

        RemoteConnectionException cause = Assert.IsType<RemoteConnectionException>(Assert.Single(sink.Ends));
        Assert.False(cause.IsTransient);
        Assert.Equal(server.Link.Endpoint, cause.Endpoint);
        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => read));
    }

    // No lock is held while the sink runs, so it may use its own channel.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_sink_may_write_and_ask_and_close()
    {
        await using var server = new ChannelServer();
        SshChannel? channel = null;
        Task? write = null;
        Task? note = null;
        var sink = new RecordingSink
        {
            OnText = text =>
            {
                if (text == "close")
                {
                    Assert.True(channel!.DisposeAsync().AsTask().IsCompletedSuccessfully);
                }
                else
                {
                    write = channel!.WriteAsync(Encoding.ASCII.GetBytes($"echo of {text}"), Token).AsTask();
                    note = channel.NotifyAsync("note", ReadOnlyMemory<byte>.Empty, Token).AsTask();
                }
            },
        };
        channel = await server.OpenAsync(SshErrorOutput.Discard, sink);
        SshChannel probe = await server.OpenAsync();
        server.Link.HoldsSends = true;
        server.Send(SshMessage.ChannelData, channel.Id, "it"u8.ToArray());
        await server.SettleAsync(probe);
        server.Link.HoldsSends = false;
        await server.ExpectAsync("REQUEST 1000 note False", "DATA 1000 echo of it");
        await write!;
        await note!;

        server.Send(SshMessage.ChannelData, channel.Id, "close"u8.ToArray());
        server.Send(SshMessage.ChannelData, channel.Id, "late"u8.ToArray());
        Assert.Equal(new[] { "CLOSE 1000" }, await server.FlushAsync(probe));
        Assert.Equal(new[] { "it", "close" }, sink.Lines);
    }

    // What a sink has taken counts as read, and it never has to be waited for.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_sink_gives_the_window_back_and_lets_it_grow()
    {
        const int KiB = 1024;
        const int MiB = 1024 * KiB;
        var clock = new ManualClock();
        await using var server = new ChannelServer(time: clock);
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Discard, new RecordingSink());
        SshChannel probe = await server.OpenAsync();

        var lines = new List<string>();
        for (int i = 0; i < 32; i++)
        {
            server.Send(SshMessage.ChannelData, channel.Id, new byte[32 * KiB]);
            lines.AddRange(await server.FlushAsync(probe));
        }

        Assert.Equal(new[] { $"ADJUST 1000 {512 * KiB}", $"ADJUST 1000 {(512 * KiB) + (2 * MiB)}" }, lines);
    }

    private sealed class RecordingSink : IRemoteByteSink
    {
        private readonly List<string> _lines = [];
        private readonly List<RemoteException?> _ends = [];

        public Action<string>? OnText { get; init; }

        // Done at each call.
        public Action? Meanwhile { get; init; }

        public string[] Lines
        {
            get
            {
                lock (_lines)
                {
                    return [.. _lines];
                }
            }
        }

        // What each end came with.
        public RemoteException?[] Ends
        {
            get
            {
                lock (_lines)
                {
                    return [.. _ends];
                }
            }
        }

        public void OnData(ReadOnlySpan<byte> data)
        {
            string text = Encoding.ASCII.GetString(data);
            Add(text);
            OnText?.Invoke(text);
        }

        public void OnEnd(RemoteException? cause)
        {
            Add(cause?.Message ?? "end");
            lock (_lines)
            {
                _ends.Add(cause);
            }
        }

        private void Add(string line)
        {
            Meanwhile?.Invoke();
            lock (_lines)
            {
                _lines.Add(line);
            }
        }
    }
}
