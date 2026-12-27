using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// How the send loop goes round: what it puts into one write, in which order, and that it forgets nobody.
public sealed class SshTransportSendTests
{
    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Four full packets go into one write: fewer cost throughput, and more would stand in front of a keystroke that is typed
    // behind them. A CHANNEL_DATA with 32 KiB is 32,777 bytes of payload. Under AES-GCM it has 6 bytes of padding, and with the
    // length field, the length of the padding and the tag it is a packet of 32,804 bytes.
    [Fact(Timeout = 30_000)]
    public async Task One_write_takes_four_full_packets()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        byte[] data = TransportMessage.ChannelData(await run.OpenEchoAsync(), new byte[32 * 1024]);
        await run.RoundTripAsync();
        await run.StopWritingAsync();
        int writes = run.Wire.Writes.Length;

        handler.Send(data, data, data, data, data, data, data, data, data);
        run.Wire.GoOnWriting();
        await TransportRun.UntilAsync(() => run.Wire.Writes.Length == writes + 3);

        Assert.Equal([4 * 32_804, 4 * 32_804, 32_804], run.Wire.Writes[writes..]);
        await run.EndAsync();
    }

    // A route's stream may keep what it is given until it is flushed, and this server waits for the first line. Every other test
    // of the transport needs the flushes too, but would only wait for a server that never answers.
    [Fact(Timeout = 30_000)]
    public async Task Each_write_is_flushed()
    {
        var wire = new MemoryDuplex();
        var watched = new WatchedStream(wire.First);
        await using var run = new TransportRun(_clock);
        Task<SshTransport> connect = run.ConnectAsync(watched);
        await TransportRun.UntilAsync(() => watched.Writes.Length == 1);

        wire.Second.EndWriting();

        await Assert.ThrowsAsync<RemoteConnectionException>(() => connect);
        Assert.Single(watched.Writes);
        Assert.Equal(1, watched.Flushes);
    }

    // What the transport owes goes ahead of what the layer above has waiting, or a busy transfer would keep it for ever. A PONG
    // with one byte of data is a packet of 36 bytes, and there is room for four full ones behind it.
    [Fact(Timeout = 30_000)]
    public async Task The_transports_own_messages_go_first()
    {
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();
        byte[] data = TransportMessage.ChannelData(await run.OpenEchoAsync(), new byte[32 * 1024]);
        await run.RoundTripAsync();
        await run.StopWritingAsync();
        int writes = run.Wire.Writes.Length;

        handler.Send(data, data, data, data, data);
        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ping, 1));
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        await handler.ReceiveAsync(SshMessage.GlobalRequest);
        run.Wire.GoOnWriting();
        await TransportRun.UntilAsync(() => run.Wire.Writes.Length == writes + 2);

        Assert.Equal([36 + (4 * 32_804), 32_804], run.Wire.Writes[writes..]);
        await run.EndAsync();
    }

    // Eight threads ask at any moment: while a round is under way, just before the loop goes to sleep, and in the middle of a key
    // exchange, behind which the loop asks by itself. A request that got lost would stop its thread, which goes on only once its
    // message has arrived.
    [Fact(Timeout = 60_000)]
    public async Task No_request_to_send_is_ever_lost()
    {
        const int Threads = 8;
        const int Rounds = 50;
        await using var run = new TransportRun(_clock);
        TransportHandler handler = await run.LogInAsync();

        Task[] senders =
        [
            .. Enumerable
                .Range(0, Threads)
                .Select(_ =>
                    Task.Run(
                        async () =>
                        {
                            for (int round = 0; round < Rounds; round++)
                            {
                                handler.Send(TransportMessage.GlobalRequest("one of many", wantsReply: true));
                                await handler.ReceiveAsync(SshMessage.RequestSuccess);
                            }
                        },
                        Token
                    )
                ),
        ];
        Task all = Task.WhenAll(senders);
        while (!all.IsCompleted)
        {
            run.Transport.RequestRekey();
            await Task.WhenAny(all, run.Peer.RekeyAsync()).WaitAsync(Token);
        }

        await all;
        await run.EndAsync();
    }

    // A layer that has something to send when it is attached is asked without a word of its own.
    [Fact(Timeout = 30_000)]
    public async Task Attach_counts_as_a_request_to_send()
    {
        await using var run = new TransportRun(_clock);
        SshTransport transport = await run.ConnectAsync();
        var handler = new TransportHandler(transport);
        handler.Keep(TransportMessage.ServiceRequest);

        transport.Attach(handler);

        await handler.ReceiveAsync(SshMessage.ServiceAccept);
    }
}
