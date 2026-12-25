using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Channels;

// The messages of RFC 4254 that this side sends. Those that carry a caller's text and data are built when the caller makes
// them, so that one that is too long is refused there and what the caller gave may change afterwards. The others are written
// straight into the packet; they are short, and each of them returns its length.
[Experimental("DRREMOTE001")]
internal static class SshChannelMessages
{
    // All that RFC 4253 section 6.1 lets a side send in a payload. A longer message would never fit a packet, and everything
    // behind it would wait for ever. Only CHANNEL_DATA may be longer, by the DataOffset bytes in front of its data.
    private const int MaxLength = 32_768;

    // Where the data stands in a CHANNEL_DATA: behind the number, the peer's id and the data's length.
    internal const int DataOffset = 1 + (2 * sizeof(uint));

    // Whether a CHANNEL_REQUEST can carry so many bytes behind its flag. The type is US-ASCII.
    public static bool FitsRequest(string type, long extraLength) =>
        1 + (2 * sizeof(uint)) + type.Length + 1 + extraLength <= MaxLength;

    // A CHANNEL_OPEN, all but this side's id and window. SetOpener fills them in as soon as the channel has them.
    public static byte[] Open(string type, int maxPacket, ReadOnlySpan<byte> extra)
    {
        using var message = new WireBuffer();
        message.WriteByte(SshMessage.ChannelOpen);
        message.WriteText(type);
        message.WriteUInt32(0);
        message.WriteUInt32(0);
        message.WriteUInt32((uint)maxPacket);
        return End(message, extra);
    }

    public static void SetOpener(Span<byte> open, uint id, int window)
    {
        int typeLength = BinaryPrimitives.ReadInt32BigEndian(open[1..]);
        Span<byte> numbers = open[(1 + sizeof(uint) + typeLength)..];
        BinaryPrimitives.WriteUInt32BigEndian(numbers, id);
        BinaryPrimitives.WriteUInt32BigEndian(numbers[sizeof(uint)..], (uint)window);
    }

    public static byte[] Request(uint peerId, string type, bool wantsReply, ReadOnlySpan<byte> extra)
    {
        using var message = new WireBuffer();
        message.WriteByte(SshMessage.ChannelRequest);
        message.WriteUInt32(peerId);
        message.WriteText(type);
        message.WriteBoolean(wantsReply);
        return End(message, extra);
    }

    // One that wants a reply.
    public static byte[] GlobalRequest(string name, ReadOnlySpan<byte> extra)
    {
        using var message = new WireBuffer();
        message.WriteByte(SshMessage.GlobalRequest);
        message.WriteText(name);
        message.WriteBoolean(true);
        return End(message, extra);
    }

    // The failure that answers a global request.
    public static int WriteRequestFailure(Span<byte> destination)
    {
        destination[0] = SshMessage.RequestFailure;
        return 1;
    }

    // Takes a channel that the peer wanted to open.
    public static int WriteOpenConfirmation(Span<byte> destination, uint peerId, uint id, int window, int maxPacket)
    {
        destination[0] = SshMessage.ChannelOpenConfirmation;
        BinaryPrimitives.WriteUInt32BigEndian(destination[1..], peerId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[5..], id);
        BinaryPrimitives.WriteUInt32BigEndian(destination[9..], (uint)window);
        BinaryPrimitives.WriteUInt32BigEndian(destination[13..], (uint)maxPacket);
        return 1 + (4 * sizeof(uint));
    }

    // Refuses it. The text has no language.
    public static int WriteOpenFailure(Span<byte> destination, uint peerId, SshChannelOpenFailure reason, ReadOnlySpan<byte> text)
    {
        const int TextOffset = 1 + (3 * sizeof(uint));
        destination[0] = SshMessage.ChannelOpenFailure;
        BinaryPrimitives.WriteUInt32BigEndian(destination[1..], peerId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[5..], (uint)reason);
        BinaryPrimitives.WriteInt32BigEndian(destination[9..], text.Length);
        text.CopyTo(destination[TextOffset..]);
        BinaryPrimitives.WriteUInt32BigEndian(destination[(TextOffset + text.Length)..], 0);
        return TextOffset + text.Length + sizeof(uint);
    }

    public static int WriteWindowAdjust(Span<byte> destination, uint peerId, uint bytes)
    {
        destination[0] = SshMessage.ChannelWindowAdjust;
        BinaryPrimitives.WriteUInt32BigEndian(destination[1..], peerId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[5..], bytes);
        return 1 + (2 * sizeof(uint));
    }

    // A message that is all said with the number and the peer's id: EOF, CLOSE, and the failure that answers a request.
    public static int WriteId(Span<byte> destination, byte number, uint peerId)
    {
        destination[0] = number;
        BinaryPrimitives.WriteUInt32BigEndian(destination[1..], peerId);
        return 1 + sizeof(uint);
    }

    // What stands in front of the data in a CHANNEL_DATA. It is DataOffset bytes long.
    public static void WriteDataHeader(Span<byte> destination, uint peerId, int length)
    {
        destination[0] = SshMessage.ChannelData;
        BinaryPrimitives.WriteUInt32BigEndian(destination[1..], peerId);
        BinaryPrimitives.WriteInt32BigEndian(destination[5..], length);
    }

    private static byte[] End(WireBuffer message, ReadOnlySpan<byte> extra)
    {
        long length = message.Length + (long)extra.Length;
        if (length > MaxLength)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The message would be {length} bytes long. An SSH packet carries at most {MaxLength}."
                ),
                nameof(extra)
            );
        }

        message.WriteBytes(extra);
        return message.Span.ToArray();
    }
}
