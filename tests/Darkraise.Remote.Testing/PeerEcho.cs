using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The server that a MemoryPacketLink plays while it echoes (RFC 4254). It confirms every open under the client's own number,
// grants every request that wants a reply and sends each CHANNEL_DATA back together with the window it took. What the client
// has no window for waits here, and its own window with it. An EOF comes back behind the data, a CLOSE at once.
// A client that names a channel which is not open, or sends more than its window, ends the link with a
// RemoteProtocolException. The link's sending loop alone calls it, and nothing is allocated for a packet once the buffers
// have grown.
[Experimental("DRREMOTE001")]
internal sealed class PeerEcho(MemoryPacketLink link)
{
    private const int Window = 2 * 1024 * 1024;
    private const int MaxPacket = 32 * 1024;

    // A CHANNEL_DATA in front of its bytes: number, channel, length.
    private const int DataOffset = 9;

    private readonly Dictionary<uint, EchoChannel> _channels = [];
    private readonly byte[] _message = new byte[DataOffset + MaxPacket];

    // Takes a payload of the client and delivers what the server says to it.
    public void Take(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload, "The message to the echo server", link.Endpoint);
        byte number = reader.ReadByte();
        switch (number)
        {
            case SshMessage.GlobalRequest:
                _ = reader.ReadString();
                if (reader.ReadBoolean())
                {
                    link.Deliver([SshMessage.RequestSuccess]);
                }

                break;
            case SshMessage.ChannelOpen:
                _ = reader.ReadString();
                Open(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
                break;
            case >= SshMessage.ChannelWindowAdjust and <= SshMessage.ChannelRequest:
                uint id = reader.ReadUInt32();
                if (!_channels.TryGetValue(id, out EchoChannel? channel))
                {
                    throw Violation($"message {number} names channel {id}, which is not open");
                }

                TakeOnChannel(number, id, channel, ref reader);
                break;
        }
    }

    private void Open(uint id, uint window, uint maxPacket)
    {
        if (maxPacket == 0)
        {
            throw Violation($"channel {id} takes packets of 0 bytes");
        }

        if (!_channels.TryAdd(id, new EchoChannel { Window = window, MaxPacket = (int)Math.Min(maxPacket, MaxPacket) }))
        {
            throw Violation($"channel {id} is opened a second time");
        }

        Span<byte> confirmation = stackalloc byte[17];
        confirmation[0] = SshMessage.ChannelOpenConfirmation;
        BinaryPrimitives.WriteUInt32BigEndian(confirmation[1..], id);
        BinaryPrimitives.WriteUInt32BigEndian(confirmation[5..], id);
        BinaryPrimitives.WriteUInt32BigEndian(confirmation[9..], Window);
        BinaryPrimitives.WriteUInt32BigEndian(confirmation[13..], MaxPacket);
        link.Deliver(confirmation);
    }

    private void TakeOnChannel(byte number, uint id, EchoChannel channel, ref WireReader reader)
    {
        switch (number)
        {
            case SshMessage.ChannelWindowAdjust:
                channel.Window += reader.ReadUInt32();
                Echo(id, channel);
                break;
            case SshMessage.ChannelData:
                ReadOnlySpan<byte> data = reader.ReadString();
                channel.Room -= data.Length;
                if (channel.Room < 0 || channel.HasEnded)
                {
                    throw Violation($"channel {id} got data past its window or behind its EOF");
                }

                channel.Waiting.Append(data);
                Echo(id, channel);
                break;
            case SshMessage.ChannelEof:
                channel.HasEnded = true;
                Echo(id, channel);
                break;
            case SshMessage.ChannelClose:
                _channels.Remove(id);
                Say(SshMessage.ChannelClose, id);
                break;
            case SshMessage.ChannelRequest:
                _ = reader.ReadString();
                if (reader.ReadBoolean())
                {
                    Say(SshMessage.ChannelSuccess, id);
                }

                break;
        }
    }

    // Sends back what the client has a window for.
    private void Echo(uint id, EchoChannel channel)
    {
        while (channel.Waiting.Count > 0 && channel.Window > 0)
        {
            int count = channel.Waiting.Take(_message.AsSpan(DataOffset, (int)Math.Min(channel.Window, channel.MaxPacket)));
            _message[0] = SshMessage.ChannelData;
            BinaryPrimitives.WriteUInt32BigEndian(_message.AsSpan(1), id);
            BinaryPrimitives.WriteInt32BigEndian(_message.AsSpan(5), count);
            channel.Window -= count;
            link.Deliver(_message.AsSpan(0, DataOffset + count));

            channel.Room += count;
            Say(SshMessage.ChannelWindowAdjust, id, (uint)count);
        }

        if (channel is { HasEnded: true, HasSaidSo: false, Waiting.Count: 0 })
        {
            channel.HasSaidSo = true;
            Say(SshMessage.ChannelEof, id);
        }
    }

    private void Say(byte number, uint id, uint? value = null)
    {
        Span<byte> message = stackalloc byte[9];
        message[0] = number;
        BinaryPrimitives.WriteUInt32BigEndian(message[1..], id);
        BinaryPrimitives.WriteUInt32BigEndian(message[5..], value ?? 0);
        link.Deliver(message[..(value is null ? 5 : 9)]);
    }

    private RemoteProtocolException Violation(string fault) => new($"The client broke the protocol: {fault}.", link.Endpoint);

    private sealed class EchoChannel
    {
        // What the client takes yet, and in what pieces.
        public long Window { get; set; }

        public int MaxPacket { get; init; }

        // What the client may still send.
        public int Room { get; set; } = PeerEcho.Window;

        public MemoryDuplexBuffer Waiting { get; } = new();

        public bool HasEnded { get; set; }

        public bool HasSaidSo { get; set; }
    }
}
