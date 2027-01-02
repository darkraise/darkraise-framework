namespace Darkraise.Audio.Opus;

/// <summary>Which part of Opus made a frame.</summary>
internal enum OpusMode
{
    None,

    /// <summary>For voices.</summary>
    Silk,

    /// <summary>Both, SILK up to 8 kHz and CELT above.</summary>
    Both,

    /// <summary>For music and short delays.</summary>
    Celt,
}

/// <summary>What the first byte of a packet tells.</summary>
/// <param name="Mode">What made it.</param>
/// <param name="Bandwidth">0 for 4 kHz, then 6, 8, 12 and 20.</param>
/// <param name="FrameLength">Samples of 48 kHz in each frame.</param>
/// <param name="Channels">1 or 2.</param>
internal readonly record struct OpusFormat(OpusMode Mode, int Bandwidth, int FrameLength, int Channels);

/// <summary>Finds the frames in a packet of Opus.</summary>
internal static class OpusPacket
{
    internal const int MostFrames = 48;

    /// <summary>The most samples of 48 kHz a packet can have.</summary>
    internal const int MostLength = 5760;

    private const int MostBytes = 1275;

    internal static OpusFormat ReadFormat(byte first)
    {
        int channels = (first & 4) != 0 ? 2 : 1,
            kind = first >> 3;
        return kind switch
        {
            >= 16 => new OpusFormat(OpusMode.Celt, kind >> 2 == 4 ? 0 : (kind >> 2) - 3, 120 << (kind & 3), channels),
            >= 12 => new OpusFormat(OpusMode.Both, (kind >> 1) - 3, 480 << (kind & 1), channels),
            _ => new OpusFormat(OpusMode.Silk, kind >> 2, (kind & 3) == 3 ? 2880 : 480 << (kind & 3), channels),
        };
    }

    /// <summary>Finds the frames.</summary>
    /// <param name="packet">The packet, or several of which this is the first.</param>
    /// <param name="tellsLength">Whether the packet tells its own length, as all but the last of several do.</param>
    /// <param name="frames">Gets start and length of up to 48 frames.</param>
    /// <param name="count">How many there are.</param>
    /// <param name="end">Where the packet ends.</param>
    /// <returns>False when it is damaged.</returns>
    internal static bool TryRead(
        ReadOnlySpan<byte> packet,
        bool tellsLength,
        Span<(int Start, int Length)> frames,
        out int count,
        out int end
    )
    {
        count = end = 0;
        if (packet.IsEmpty)
            return false;
        int at = 1,
            limit = packet.Length,
            padding = 0,
            kind = packet[0] & 3;
        bool isEven = kind != 2;
        count = kind == 0 ? 1 : 2;
        if (kind == 3)
        {
            if (at >= limit)
                return false;
            int head = packet[at++];
            count = head & 63;
            isEven = (head & 128) == 0;
            if (count == 0 || count * ReadFormat(packet[0]).FrameLength > MostLength)
                return false;
            if ((head & 64) != 0)
            {
                int more;
                do
                {
                    if (at >= limit)
                        return false;
                    more = packet[at++];
                    padding += Math.Min(more, 254);
                    if (padding > limit - at)
                        return false;
                } while (more == 255);
                limit -= padding;
            }
        }

        Span<int> lengths = stackalloc int[MostFrames];
        int told = tellsLength ? count : count - 1;
        if (isEven)
        {
            int each;
            if (tellsLength)
            {
                if (!TryReadLength(packet[..limit], ref at, out each) || (long)each * count > limit - at)
                    return false;
            }
            else
            {
                each = (limit - at) / count;
                if (each * count != limit - at)
                    return false;
            }

            lengths[..count].Fill(each);
        }
        else
        {
            int sum = 0;
            for (int i = 0; i < told; i++)
            {
                if (!TryReadLength(packet[..limit], ref at, out lengths[i]))
                    return false;
                sum += lengths[i];
            }

            if (sum > limit - at)
                return false;
            if (!tellsLength)
                lengths[count - 1] = limit - at - sum;
        }

        for (int i = 0; i < count; i++)
        {
            if (lengths[i] > MostBytes)
                return false;
            frames[i] = (at, lengths[i]);
            at += lengths[i];
        }

        end = at + padding;
        return true;
    }

    private static bool TryReadLength(ReadOnlySpan<byte> packet, ref int at, out int length)
    {
        length = 0;
        if (at >= packet.Length)
            return false;
        length = packet[at++];
        if (length < 252)
            return true;
        if (at >= packet.Length)
            return false;
        length += 4 * packet[at++];
        return true;
    }
}
