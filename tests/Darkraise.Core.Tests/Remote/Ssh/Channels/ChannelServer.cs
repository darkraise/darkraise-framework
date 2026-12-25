using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// The server at the other end of a multiplexer, on a link in memory. A test writes the server's messages from the fields of
// RFC 4254 and reads the client's as one line of text each. A channel has another number on the server's side than on the
// client's, so that one taken for the other shows.
internal sealed class ChannelServer : IAsyncDisposable
{
    // What the server gives a channel unless a test says otherwise.
    public const uint Window = 2 * 1024 * 1024;
    public const uint Packet = 32 * 1024;

    // The most time a test may take. What goes wrong with channels is most often a wait that never ends.
    public const int Limit = 30_000;

    private const int LongestText = 40;

    private readonly CancellationTokenRegistration _timeout;

    public ChannelServer(RemoteLimits? limits = null, TimeProvider? time = null, ISimpleLogger? logger = null)
    {
        Link = new MemoryPacketLink(limits: limits, time: time, logger: logger);
        Client = new SshChannelMultiplexer(Link);
        Link.Attach(Client);

        // Not every wait takes a token: the one for the end of a channel does not. A test that goes on after its time ends the
        // whole run, so its token ends the connection, and with that whatever waits on a channel.
        _timeout = Token.Register(() =>
            Link.Abort(new RemoteConnectionException("The time of the test is over.", isTransient: false))
        );
    }

    public MemoryPacketLink Link { get; }

    public SshChannelMultiplexer Client { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The server's number of the channel that the client calls `id`.
    public static uint PeerId(uint id) => 1_000 + id;

    // A message: its number and its fields. A byte array is a string of the protocol, as text is.
    public static byte[] Message(byte number, params object[] fields)
    {
        var message = new List<byte> { number };
        foreach (object field in fields)
        {
            switch (field)
            {
                case uint value:
                    message.AddRange(Number(value));
                    break;
                case int value:
                    message.AddRange(Number((uint)value));
                    break;
                case bool value:
                    message.Add(value ? (byte)1 : (byte)0);
                    break;
                case string text:
                    message.AddRange(Field(Encoding.UTF8.GetBytes(text)));
                    break;
                case byte[] bytes:
                    message.AddRange(Field(bytes));
                    break;
                default:
                    throw new ArgumentException($"A message has no field of the type {field.GetType().Name}.", nameof(fields));
            }
        }

        return [.. message];
    }

    // A message of the client as a line. Every byte of it is looked at: one too many or too few fails here.
    public static string Describe(byte[] payload)
    {
        var reader = new WireReader(payload, "The client's message");
        byte number = reader.ReadByte();
        string line = number switch
        {
            SshMessage.GlobalRequest => $"GLOBAL {reader.ReadText()} {reader.ReadBoolean()}{Rest(ref reader)}",
            SshMessage.RequestFailure => "GLOBAL FAILURE",
            SshMessage.ChannelOpen =>
                $"OPEN {reader.ReadText()} {reader.ReadUInt32()} {reader.ReadUInt32()} {reader.ReadUInt32()}{Rest(ref reader)}",
            SshMessage.ChannelOpenConfirmation =>
                $"CONFIRM {reader.ReadUInt32()} {reader.ReadUInt32()} {reader.ReadUInt32()} {reader.ReadUInt32()}",
            SshMessage.ChannelOpenFailure =>
                $"REFUSE {reader.ReadUInt32()} {reader.ReadUInt32()} '{reader.ReadText()}' '{reader.ReadText()}'",
            SshMessage.ChannelWindowAdjust => $"ADJUST {reader.ReadUInt32()} {reader.ReadUInt32()}",
            SshMessage.ChannelData => $"DATA {reader.ReadUInt32()} {Show(reader.ReadString())}",
            SshMessage.ChannelEof => $"EOF {reader.ReadUInt32()}",
            SshMessage.ChannelClose => $"CLOSE {reader.ReadUInt32()}",
            SshMessage.ChannelRequest =>
                $"REQUEST {reader.ReadUInt32()} {reader.ReadText()} {reader.ReadBoolean()}{Rest(ref reader)}",
            SshMessage.ChannelFailure => $"FAILURE {reader.ReadUInt32()}",
            _ => string.Create(CultureInfo.InvariantCulture, $"message {number}"),
        };
        reader.ExpectEnd();
        return line;
    }

    public void Send(byte number, params object[] fields) => Link.Deliver(Message(number, fields));

    // The client's next message.
    public Task<byte[]> ReceiveAsync() => Link.ReceiveAsync(Token).AsTask();

    // The client's next messages, one for each line, are these.
    public async Task ExpectAsync(params string[] lines)
    {
        foreach (string line in lines)
        {
            Assert.Equal(line, Describe(await ReceiveAsync()));
        }
    }

    // A session that the server has confirmed.
    public async Task<SshChannel> OpenAsync(
        SshErrorOutput errorOutput = SshErrorOutput.Separate,
        IRemoteByteSink? sink = null,
        uint window = Window,
        uint packet = Packet
    )
    {
        Task<SshChannel> opening = StartOpening(errorOutput, sink);
        Confirm(await ReceiveAsync(), window, packet);
        return await opening;
    }

    public Task<SshChannel> StartOpening(
        SshErrorOutput errorOutput = SshErrorOutput.Separate,
        IRemoteByteSink? sink = null,
        CancellationToken? cancellationToken = null
    ) => Client.OpenAsync("session", ReadOnlyMemory<byte>.Empty, errorOutput, sink, cancellationToken ?? Token);

    // Answers a CHANNEL_OPEN of a session and returns the client's number in it.
    public uint Confirm(byte[] open, uint window = Window, uint packet = Packet)
    {
        uint id = IdOf(open);
        Send(SshMessage.ChannelOpenConfirmation, id, PeerId(id), window, packet);
        return id;
    }

    // The client's number in a CHANNEL_OPEN.
    public static uint IdOf(byte[] open)
    {
        Assert.Equal(SshMessage.ChannelOpen, open[0]);
        int typeLength = BinaryPrimitives.ReadInt32BigEndian(open.AsSpan(1));
        return BinaryPrimitives.ReadUInt32BigEndian(open.AsSpan(5 + typeLength));
    }

    // The bytes in a CHANNEL_WINDOW_ADJUST for the channel that the client calls `id`.
    public static uint AdjustmentOf(byte[] payload, uint id)
    {
        Assert.StartsWith($"ADJUST {PeerId(id)} ", Describe(payload), StringComparison.Ordinal);
        return BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5));
    }

    // Returns when the client has taken in all that was sent to it before. The probe is a channel that nobody else reads.
    public async Task SettleAsync(SshChannel probe)
    {
        Send(SshMessage.ChannelData, probe.Id, "."u8.ToArray());
        Assert.Equal(1, await probe.ReadAsync(new byte[1], Token));
    }

    // What the client has sent up to here, as lines. The server asks for something on the probe and reads until that is
    // refused. Channels have their turns in the order in which they became ready, so nothing that an earlier message has
    // brought about is missing then, but for the rest of a channel with more than one packet of data.
    public async Task<string[]> FlushAsync(SshChannel probe)
    {
        Send(SshMessage.ChannelRequest, probe.Id, "probe@test", true);
        string answer = $"FAILURE {PeerId(probe.Id)}";
        var lines = new List<string>();
        while (true)
        {
            string line = Describe(await ReceiveAsync());
            if (line == answer)
            {
                return [.. lines];
            }

            lines.Add(line);
        }
    }

    // Returns when another thread has been through both kinds of lock, the multiplexer's and that of channel 0: an answer that
    // nobody waits for is looked up there and dropped. A logger or a sink that does this under one of them waits for ever.
    public void PassThroughLocks() => Task.Run(() => Client.OnPacket(Message(SshMessage.ChannelSuccess, 0)), Token).Wait(Token);

    // What the client has against the server: the breach that has ended the connection. An accident in the client's own code
    // would end it as well, but the link wraps that.
    public async Task<RemoteProtocolException> BreachAsync()
    {
        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => Link.Closed.WaitAsync(Token));
        Assert.Null(breach.InnerException);
        Assert.Equal(Link.Endpoint, breach.Endpoint);
        return breach;
    }

    public async ValueTask DisposeAsync()
    {
        await _timeout.DisposeAsync();
        await Link.DisposeAsync();
    }

    private static byte[] Number(uint value)
    {
        byte[] bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Field(byte[] bytes) => [.. Number((uint)bytes.Length), .. bytes];

    private static string Rest(ref WireReader reader) =>
        reader.End ? "" : " +" + Convert.ToHexString(reader.ReadBytes(reader.Remaining));

    private static string Show(ReadOnlySpan<byte> data) =>
        data.Length <= LongestText
            ? Encoding.ASCII.GetString(data)
            : string.Create(CultureInfo.InvariantCulture, $"[{data.Length}]");
}
