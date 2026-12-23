using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using static Darkraise.Remote.Ssh.Transport.SshMessage;
using static Darkraise.Tests.Remote.Ssh.Channels.ChannelServer;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// What a server may not send, and what it may although it looks odd. The client's channels are in every state that a message
// can meet: 0 is open, 1 has had the server's EOF, 2 its CLOSE and has not answered yet, 3 was asked for and is not
// confirmed. 4 is the next number, and nobody has it yet.
public sealed class SshChannelBreachTests
{
    private const uint Open = 0;
    private const uint AtEof = 1;
    private const uint Closed = 2;
    private const uint Opening = 3;
    private const uint Unknown = 4;

    private const int StandardError = 1;

    private static readonly byte[] Text = "text"u8.ToArray();

    // Each row is what the server sends one after the other. The window of a channel is 1,000 bytes, and channel 0 has had
    // one of them already: what goes past it here does so by one byte.
    private static readonly Dictionary<string, byte[][]> Breaches = new()
    {
        ["data past the window"] = [Message(ChannelData, Open, new byte[1_000])],
        ["data past the window in two packets"] =
        [
            Message(ChannelData, Open, new byte[600]),
            Message(ChannelData, Open, new byte[400]),
        ],
        ["both outputs past the window together"] =
        [
            Message(ChannelData, Open, new byte[600]),
            Message(ChannelExtendedData, Open, StandardError, new byte[400]),
        ],
        ["output that nobody reads, before its window is back on the wire"] =
        [
            Message(ChannelExtendedData, Open, 7, new byte[600]),
            Message(ChannelExtendedData, Open, 7, new byte[400]),
        ],
        ["a confirmation with packets of 0 bytes"] = [Message(ChannelOpenConfirmation, Opening, 7, 100, 0)],
        ["an open with packets of 0 bytes"] = [Message(ChannelOpen, "x11", 7, 100, 0)],
        ["a window past 2^32 - 1"] =
        [
            Message(ChannelOpenConfirmation, Opening, 7, uint.MaxValue, 100),
            Message(ChannelWindowAdjust, Opening, 1),
        ],
        ["data behind the EOF"] = [Message(ChannelData, AtEof, Text)],
        ["error output behind the EOF"] = [Message(ChannelExtendedData, AtEof, StandardError, Text)],
        ["no data behind the EOF"] = [Message(ChannelData, AtEof, "")],
        ["a second confirmation"] = [Message(ChannelOpenConfirmation, Open, 7, 100, 100)],
        ["a confirmation after the CLOSE"] = [Message(ChannelOpenConfirmation, Closed, 7, 100, 100)],
        ["a refusal of an open channel"] = [Message(ChannelOpenFailure, Open, 1, "", "")],
        ["data before the answer"] = [Message(ChannelData, Opening, Text)],
        ["error output before the answer"] = [Message(ChannelExtendedData, Opening, StandardError, Text)],
        ["an EOF before the answer"] = [Message(ChannelEof, Opening)],
        ["a CLOSE before the answer"] = [Message(ChannelClose, Opening)],
        ["data after the CLOSE"] = [Message(ChannelData, Closed, Text)],
        ["error output after the CLOSE"] = [Message(ChannelExtendedData, Closed, StandardError, Text)],
        ["an EOF after the CLOSE"] = [Message(ChannelEof, Closed)],
        ["a second CLOSE"] = [Message(ChannelClose, Closed)],
        ["a confirmation for nobody"] = [Message(ChannelOpenConfirmation, Unknown, 7, 100, 100)],
        ["a refusal for nobody"] = [Message(ChannelOpenFailure, Unknown, 1, "", "")],
        ["data for nobody"] = [Message(ChannelData, Unknown, Text)],
        ["error output for nobody"] = [Message(ChannelExtendedData, Unknown, StandardError, Text)],
        ["an EOF for nobody"] = [Message(ChannelEof, Unknown)],
        ["a CLOSE for nobody"] = [Message(ChannelClose, Unknown)],
        ["data for the highest number there is"] = [Message(ChannelData, uint.MaxValue, Text)],
    };

    // OpenSSH's server sends its keep-alive on a channel that it has closed itself, and answers cross with a CLOSE.
    private static readonly Dictionary<string, Func<uint, byte[]>> Harmless = new()
    {
        ["an adjustment"] = id => Message(ChannelWindowAdjust, id, uint.MaxValue),
        ["a request"] = id => Message(ChannelRequest, id, "keepalive@openssh.com", true),
        ["an exit status"] = id => Message(ChannelRequest, id, "exit-status", true, 1),
        ["a success"] = id => Message(ChannelSuccess, id),
        ["a failure"] = id => Message(ChannelFailure, id),
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> BreachRows => [.. Breaches.Keys];

    public static TheoryData<string> HarmlessRows => [.. Harmless.Keys];

    [Theory(Timeout = Limit)]
    [MemberData(nameof(BreachRows))]
    public async Task Ends_the_connection(string row)
    {
        await using ChannelServer server = Server();
        SshChannel channel = await PrepareAsync(server);

        foreach (byte[] message in Breaches[row])
        {
            server.Link.Deliver(message);
        }

        RemoteProtocolException breach = await server.BreachAsync();
        Assert.Null(breach.Limit);
        Assert.Same(breach, await Assert.ThrowsAsync<RemoteProtocolException>(() => channel.Completion));
        Assert.Same(breach, await Assert.ThrowsAsync<RemoteProtocolException>(() => server.StartOpening()));
    }

    [Theory(Timeout = Limit)]
    [MemberData(nameof(HarmlessRows))]
    public async Task For_a_channel_that_is_not_open_it_is_dropped_without_an_answer(string row)
    {
        await using ChannelServer server = Server();
        SshChannel channel = await PrepareAsync(server);

        foreach (uint id in new[] { Closed, Opening, Unknown })
        {
            server.Link.Deliver(Harmless[row](id));
        }

        await server.SettleAsync(channel);
        server.Link.HoldsSends = false;
        Assert.Equal(new[] { "CLOSE 1002" }, await server.FlushAsync(channel));

        // The one that was not open yet has kept nothing of it for later.
        server.Send(ChannelOpenConfirmation, Opening, PeerId(Opening), 100, 100);
        server.Send(ChannelClose, Opening);
        Assert.Equal(new[] { "CLOSE 1003" }, await server.FlushAsync(channel));
        Assert.Equal(0, server.Link.Unknown);
    }

    // Nothing that is cut short, and nothing with more behind it than its fields, is taken for a message, and none of it
    // leaves a trace. What a type of channel or of request may add is no field, so there more is allowed.
    [Fact(Timeout = Limit)]
    public async Task A_message_ends_where_its_fields_end()
    {
        await using ChannelServer server = Server();
        SshChannel channel = await PrepareAsync(server);
        (byte[] Message, bool MayHaveMore)[] messages =
        [
            (Message(GlobalRequest, "keepalive@openssh.com", true), true),
            (Message(ChannelOpen, "x11", 7, 100, 100), true),
            (Message(ChannelOpenConfirmation, Opening, 7, 100, 100), true),
            (Message(ChannelOpenFailure, Opening, 1, "text", "en"), false),
            (Message(ChannelWindowAdjust, Open, 100), false),
            (Message(ChannelData, Open, Text), false),
            (Message(ChannelExtendedData, Open, StandardError, Text), false),
            (Message(ChannelEof, Open), false),
            (Message(ChannelClose, Open), false),
            (Message(ChannelRequest, Open, "keepalive@openssh.com", true), true),
            (Message(ChannelRequest, Open, "exit-status", false, 7), false),
            (Message(ChannelRequest, Open, "exit-signal", false, "TERM", false, "text", "en"), false),
            (Message(ChannelSuccess, Open), false),
            (Message(ChannelFailure, Open), false),
        ];

        // The receiving loop has nothing to do meanwhile, so the calls are one at a time as they are on it.
        var taken = new List<string>();
        foreach ((byte[] message, bool mayHaveMore) in messages)
        {
            for (int length = 1; length < message.Length; length++)
            {
                Try(message[..length]);
            }

            if (!mayHaveMore)
            {
                Try([.. message, 0]);
            }
        }

        Try([RequestFailure, 0]);
        Assert.Empty(taken);

        server.Link.HoldsSends = false;
        Assert.Equal(new[] { "CLOSE 1002" }, await server.FlushAsync(channel));
        Assert.False(channel.Completion.IsCompleted);

        void Try(byte[] message)
        {
            if (
                Record.Exception(() =>
                {
                    _ = server.Client.OnPacket(message);
                })
                is not RemoteProtocolException
            )
            {
                taken.Add(Convert.ToHexString(message));
            }
        }
    }

    // Some servers do not look at the most data that a packet may have. ProFTPD opens with the largest window there is.
    [Fact(Timeout = Limit)]
    public async Task A_window_may_be_used_up_in_one_packet_and_may_be_as_large_as_its_number()
    {
        await using ChannelServer server = Server();
        SshChannel channel = await server.OpenAsync(window: uint.MaxValue);

        server.Send(ChannelData, channel.Id, new byte[1_000]);
        Assert.Equal(1_000, await channel.ReadAsync(new byte[2_000], Token));
        await server.ExpectAsync("ADJUST 1000 1000");

        await channel.WriteAsync("0123456789"u8.ToArray(), Token);
        server.Send(ChannelWindowAdjust, channel.Id, 10);
        await server.SettleAsync(channel);
        server.Send(ChannelWindowAdjust, channel.Id, 1);
        await server.BreachAsync();
    }

    // The server says once that its data ends. OpenSSH, PuTTY and Paramiko take a second time for the same news.
    [Fact(Timeout = Limit)]
    public async Task A_second_eof_changes_nothing()
    {
        await using ChannelServer server = Server();
        SshChannel channel = await server.OpenAsync();
        SshChannel probe = await server.OpenAsync();

        server.Send(ChannelEof, channel.Id);
        server.Send(ChannelEof, channel.Id);
        await server.SettleAsync(probe);

        Assert.Equal(0, await channel.ReadAsync(new byte[1], Token));
        Assert.False(server.Link.Closed.IsCompleted);
    }

    private static ChannelServer Server() =>
        new(
            new RemoteLimits
            {
                InitialChannelWindow = 1_000,
                MaxChannelWindow = 1_000,
                MaxChannelPacketLength = 500,
            }
        );

    // Brings the client into the states above. Its CLOSE for the third channel waits, for the link holds the packets back.
    private static async Task<SshChannel> PrepareAsync(ChannelServer server)
    {
        SshChannel open = await server.OpenAsync();
        await server.OpenAsync();
        await server.OpenAsync();
        _ = server.StartOpening();
        Assert.Equal(Opening, IdOf(await server.ReceiveAsync()));
        server.Link.HoldsSends = true;
        server.Send(ChannelEof, AtEof);
        server.Send(ChannelClose, Closed);
        await server.SettleAsync(open);
        return open;
    }
}
