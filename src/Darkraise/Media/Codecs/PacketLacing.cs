namespace Darkraise.Media.Codecs;

/// <summary>Puts the three headers of Vorbis into one piece, as Matroska keeps them.</summary>
internal static class PacketLacing
{
    internal static byte[] Join(IReadOnlyList<ReadOnlyMemory<byte>> packets)
    {
        var data = new List<byte> { (byte)(packets.Count - 1) };
        foreach (ReadOnlyMemory<byte> packet in packets.SkipLast(1))
        {
            for (int rest = packet.Length; ; rest -= 255)
            {
                data.Add((byte)Math.Min(rest, 255));
                if (rest < 255)
                    break;
            }
        }

        foreach (ReadOnlyMemory<byte> packet in packets)
            data.AddRange(packet.Span);
        return [.. data];
    }

    /// <summary>Takes the headers apart; null when they are damaged.</summary>
    internal static ReadOnlyMemory<byte>[]? Split(ReadOnlyMemory<byte> joined)
    {
        ReadOnlySpan<byte> data = joined.Span;
        if (data.IsEmpty)
            return null;
        int count = data[0],
            at = 1;
        var lengths = new List<int>();
        for (int i = 0; i < count; i++)
        {
            long length = 0;
            int part;
            do
            {
                if (at >= data.Length)
                    return null;
                length += part = data[at++];
            } while (part == 255);
            if (length > data.Length - at)
                return null;
            lengths.Add((int)length);
        }

        if (lengths.Sum(length => (long)length) > data.Length - at)
            return null;
        lengths.Add(data.Length - at - lengths.Sum());
        var packets = new ReadOnlyMemory<byte>[lengths.Count];
        for (int i = 0; i < packets.Length; i++)
        {
            packets[i] = joined.Slice(at, lengths[i]);
            at += lengths[i];
        }

        return packets;
    }
}
