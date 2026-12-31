using System.Buffers.Binary;

namespace Darkraise.Media.Codecs;

/// <summary>What stands before the packets of Opus, and how long a packet lasts (RFC 6716 and RFC 7845).</summary>
internal static class OpusConfig
{
    /// <summary>Its times are always told in this many samples a second.</summary>
    internal const int SampleRate = 48000;

    private const int HeadLength = 19;

    internal static bool IsHead(ReadOnlySpan<byte> data) => data.Length >= HeadLength && data.StartsWith("OpusHead"u8);

    internal static int ChannelsOf(ReadOnlySpan<byte> head) => IsHead(head) ? head[9] : 0;

    /// <summary>How many samples at the start are not heard.</summary>
    internal static int PreSkipOf(ReadOnlySpan<byte> head) =>
        IsHead(head) ? BinaryPrimitives.ReadUInt16LittleEndian(head[10..]) : 0;

    /// <summary>Makes a head for sound whose file has none.</summary>
    /// <param name="channels">1 to 8, in the order of Vorbis.</param>
    /// <param name="preSkip">How many samples at the start are not heard.</param>
    /// <param name="isApart">Whether two channels are two streams, and not one.</param>
    internal static byte[] Create(int channels, int preSkip, bool isApart)
    {
        byte[] head = [.. "OpusHead"u8, 1, (byte)channels, (byte)preSkip, (byte)(preSkip >> 8), 0x80, 0xBB, 0, 0, 0, 0, 0];
        if (channels <= 2 && !isApart)
            return head;
        // For each number of channels: the streams, those of them with two channels, and the channel of the stream that is heard.
        ReadOnlySpan<byte> map = channels switch
        {
            1 => [1, 0, 0],
            2 => [2, 0, 0, 1],
            3 => [2, 1, 0, 2, 1],
            4 => [2, 2, 0, 1, 2, 3],
            5 => [3, 2, 0, 4, 1, 2, 3],
            6 => [4, 2, 0, 4, 1, 2, 3, 5],
            7 => [4, 3, 0, 4, 1, 2, 3, 5, 6],
            _ => [5, 3, 0, 6, 1, 2, 3, 4, 5, 7],
        };
        head[^1] = (byte)(isApart ? 255 : 1);
        return [.. head, .. map];
    }

    /// <summary>Makes the head of the <c>dOps</c> box of an MP4 file, which has the greatest byte first; null when it is damaged.</summary>
    internal static byte[]? FromBox(ReadOnlySpan<byte> box)
    {
        const int BoxLength = 11;
        if (box.Length < BoxLength || box[0] != 0)
            return null;
        byte[] head = [.. "OpusHead"u8, 1, .. box[1..]];
        Turn(head);
        return head;
    }

    /// <summary>Makes the <c>dOps</c> box of a head.</summary>
    internal static byte[] ToBox(ReadOnlySpan<byte> head)
    {
        byte[] turned = head.ToArray();
        Turn(turned);
        turned[8] = 0;
        return turned[8..];
    }

    /// <summary>How many samples a packet has, at 48,000 a second; 0 when it is damaged.</summary>
    internal static int SamplesOf(ReadOnlySpan<byte> packet)
    {
        const int Most = 5760;
        if (packet.IsEmpty)
            return 0;
        int kind = packet[0] >> 3,
            frames = (packet[0] & 3) switch
            {
                0 => 1,
                1 or 2 => 2,
                _ => packet.Length > 1 ? packet[1] & 63 : 0,
            };
        int samples = kind switch
        {
            < 12 => (kind & 3) == 3 ? 2880 : 480 << (kind & 3),
            < 16 => 480 << (kind & 1),
            _ => 120 << (kind & 3),
        };
        return samples * frames <= Most ? samples * frames : 0;
    }

    private static void Turn(Span<byte> head)
    {
        head.Slice(10, 2).Reverse();
        head.Slice(12, 4).Reverse();
        head.Slice(16, 2).Reverse();
    }
}
