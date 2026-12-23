using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using static Darkraise.Tests.Remote.Ssh.Channels.ChannelServer;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// The server of SshChannelScheduleTests. It serves any number of channels, each by its plan: it keeps to the client's
// windows, looks whether the client keeps to its own, and answers as RFC 4254 asks it to. Its windows and packets are of all
// sizes, many of them so small that writes wait in the middle.
internal sealed class ScheduledServer : IAsyncDisposable
{
    // Small enough that the client has to give its windows back many times, and that they grow.
    private static readonly RemoteLimits Limits = new() { InitialChannelWindow = 40_000, MaxChannelWindow = 200_000 };

    private readonly Dictionary<uint, ServedChannel> _channels = [];
    private readonly ConcurrentDictionary<int, TaskCompletionSource<byte[]>> _received = new();

    // The channels that this server wanted to open and that are not refused yet.
    private readonly HashSet<uint> _opens = [];
    private int _unanswered;

    private readonly Random _random;
    private uint _lastId;

    public ScheduledServer(int seed)
    {
        _random = new Random(seed);
        Client = new SshChannelMultiplexer(Link);
        Link.Attach(Client);
    }

    public MemoryPacketLink Link { get; } = new(limits: Limits);

    public SshChannelMultiplexer Client { get; }

    // How many refusals the client owes this server. Read from any thread.
    public int Unanswered => Volatile.Read(ref _unanswered);

    // All that the client has written to a channel, once both sides have closed it.
    public Task<byte[]> ReceivedAsync(int seed) => ReceivedOf(seed).Task.WaitAsync(TestContext.Current.CancellationToken);

    // Serves until the link closes. It is the only one that touches the channels.
    public async Task ServeAsync()
    {
        while (true)
        {
            byte[] payload;
            try
            {
                payload = await Link.ReceiveAsync(TestContext.Current.CancellationToken);
            }
            catch (EndOfStreamException)
            {
                return;
            }

            Serve(payload);
        }
    }

    public ValueTask DisposeAsync() => Link.DisposeAsync();

    private TaskCompletionSource<byte[]> ReceivedOf(int seed) =>
        _received.GetOrAdd(
            seed,
            static _ => new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously)
        );

    private void Serve(byte[] payload)
    {
        var reader = new WireReader(payload, "The client's message");
        byte number = reader.ReadByte();
        switch (number)
        {
            case SshMessage.ChannelOpen:
                Open(ref reader);
                return;
            case SshMessage.ChannelOpenFailure:
                Assert.True(_opens.Remove(reader.ReadUInt32()), "The client refused a channel that nobody has asked for.");
                Volatile.Write(ref _unanswered, _opens.Count);
                Assert.Equal(3u, reader.ReadUInt32());
                return;
        }

        uint id = reader.ReadUInt32();
        Assert.True(
            _channels.TryGetValue(id, out ServedChannel? channel),
            $"Message {number} is for channel {id}, which is closed."
        );
        switch (number)
        {
            case SshMessage.ChannelWindowAdjust:
                channel.Window += reader.ReadUInt32();
                Assert.InRange(channel.Window, 0, Limits.MaxChannelWindow);
                break;
            case SshMessage.ChannelData:
                Take(channel, reader.ReadString());
                break;
            case SshMessage.ChannelEof:
                Assert.False(channel.HasEof, "The client ended its data twice.");
                channel.HasEof = true;
                break;
            case SshMessage.ChannelClose:
                Close(channel);
                _channels.Remove(id);
                ReceivedOf(channel.Plan.Seed).SetResult([.. channel.Received]);
                return;
            case SshMessage.ChannelRequest:
                Assert.Equal("even", reader.ReadText());
                Assert.True(reader.ReadBoolean());
                bool isEven = reader.ReadByte() % 2 == 0;
                if (!channel.HasSentClose)
                {
                    Send(isEven ? SshMessage.ChannelSuccess : SshMessage.ChannelFailure, channel.ClientId);
                }

                break;
            case SshMessage.ChannelFailure:
                channel.Asked--;
                Assert.False(channel.Asked < 0, "The client answered a request that nobody has made.");
                break;
            default:
                Assert.Fail($"The client sent message {number}.");
                break;
        }

        Go(channel);
    }

    private void Open(ref WireReader reader)
    {
        Assert.Equal("session", reader.ReadText());
        uint clientId = reader.ReadUInt32();
        uint window = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        var plan = new SchedulePlan((int)reader.ReadUInt32());
        if (plan.IsRefused)
        {
            Send(SshMessage.ChannelOpenFailure, clientId, 4, "too many", "");
            return;
        }

        var channel = new ServedChannel(plan, clientId)
        {
            Window = window,
            Granted = _random.Next(20_000),
            Packet = _random.Next(3) == 0 ? _random.Next(100, 2_000) : 32_768,
        };
        _channels.Add(++_lastId, channel);
        Send(SshMessage.ChannelOpenConfirmation, clientId, _lastId, channel.Granted, channel.Packet);
        Go(channel);
    }

    private void Take(ServedChannel channel, ReadOnlySpan<byte> data)
    {
        Assert.False(channel.HasEof, "The client sent data behind its EOF.");
        Assert.InRange(data.Length, 1, Math.Min(channel.Packet, channel.Granted));
        channel.Received.AddRange(data);
        channel.Granted -= data.Length;
        if (!channel.HasSentClose && channel.Granted < 1_000)
        {
            Grant(channel);
        }
    }

    private void Grant(ServedChannel channel)
    {
        int more = _random.Next(1, 30_000);
        channel.Granted += more;
        Send(SshMessage.ChannelWindowAdjust, channel.ClientId, more);
    }

    // Sends all of the data that the window lets through, and then does what the plan says for the end.
    private void Go(ServedChannel channel)
    {
        if (channel.HasSentClose)
        {
            return;
        }

        if (channel.Granted < 1_000)
        {
            Grant(channel);
        }

        while (channel.Sent < channel.Plan.ServerBytes && channel.Window > 0)
        {
            int length = (int)
                Math.Min(channel.Window, Math.Min(channel.Plan.ServerBytes - channel.Sent, _random.Next(1, 32_769)));
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = SshChannelScheduleTests.ServerByte(channel.Plan.Seed, channel.Sent + i);
            }

            Send(SshMessage.ChannelData, channel.ClientId, data);
            channel.Sent += length;
            channel.Window -= length;
            Disturb(channel);
        }

        if (channel.Sent < channel.Plan.ServerBytes || channel.Plan.End == ScheduledEnd.None)
        {
            return;
        }

        if (channel.Plan.End == ScheduledEnd.Close)
        {
            Close(channel);
        }
        else
        {
            if (!channel.HasSentEof)
            {
                channel.HasSentEof = true;
                Send(SshMessage.ChannelEof, channel.ClientId);
            }

            if (channel.HasEof)
            {
                Close(channel);
            }
        }
    }

    // What a server may say at any time, and what the client has to answer.
    private void Disturb(ServedChannel channel)
    {
        switch (_random.Next(8))
        {
            case 0:
                channel.Asked++;
                Send(SshMessage.ChannelRequest, channel.ClientId, "keepalive@openssh.com", true);
                break;
            case 1:
                _opens.Add(++_lastId);
                Volatile.Write(ref _unanswered, _opens.Count);
                Send(SshMessage.ChannelOpen, "x11", _lastId, 1_000, 1_000);
                break;
            case 2 when channel.Window > 0:
                channel.Window--;
                Send(SshMessage.ChannelExtendedData, channel.ClientId, 1, "!"u8.ToArray());
                break;
        }
    }

    private void Close(ServedChannel channel)
    {
        if (!channel.HasSentClose)
        {
            channel.HasSentClose = true;
            Send(SshMessage.ChannelClose, channel.ClientId);
        }
    }

    private void Send(byte number, params object[] fields) => Link.Deliver(Message(number, fields));

    private sealed class ServedChannel(SchedulePlan plan, uint clientId)
    {
        public SchedulePlan Plan { get; } = plan;

        public uint ClientId { get; } = clientId;

        // What the client takes yet.
        public long Window { get; set; }

        // What the client may still send, and how much of it in one packet.
        public int Granted { get; set; }

        public int Packet { get; init; }

        public int Sent { get; set; }

        // The requests of this side that are not answered yet.
        public int Asked { get; set; }

        public bool HasSentEof { get; set; }

        public bool HasSentClose { get; set; }

        public bool HasEof { get; set; }

        public List<byte> Received { get; } = [];
    }
}
