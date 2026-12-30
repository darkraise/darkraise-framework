using System.Buffers.Binary;

namespace Darkraise.Media.Codecs;

/// <summary>
/// The units of H.264 and HEVC in their two forms: behind a start code, as in transport streams, and behind their length, as in
/// files.
/// </summary>
internal static class NalUnits
{
    internal const int LengthSize = 4;

    /// <summary>Finds the units that stand behind start codes.</summary>
    internal static List<Range> Find(ReadOnlySpan<byte> stream)
    {
        var units = new List<Range>();
        int start = -1;
        for (int at = 0; at < stream.Length; )
        {
            int next = stream[at..].IndexOf((ReadOnlySpan<byte>)[0, 0, 1]);
            int end = next < 0 ? stream.Length : at + next;
            if (start >= 0)
                Add(start, end, stream);
            if (next < 0)
                break;
            start = at = end + 3;
        }

        return units;

        void Add(int from, int to, ReadOnlySpan<byte> bytes)
        {
            // Zeros behind a unit belong to the next start code.
            while (to > from && bytes[to - 1] == 0)
                to--;
            if (to > from)
                units.Add(from..to);
        }
    }

    /// <summary>Puts units into one piece, each behind its length.</summary>
    internal static byte[] Join(ReadOnlySpan<byte> stream, IReadOnlyList<Range> units)
    {
        byte[] joined = new byte[units.Sum(unit => LengthSize + unit.End.Value - unit.Start.Value)];
        int at = 0;
        foreach (Range unit in units)
        {
            ReadOnlySpan<byte> bytes = stream[unit];
            BinaryPrimitives.WriteInt32BigEndian(joined.AsSpan(at), bytes.Length);
            bytes.CopyTo(joined.AsSpan(at + LengthSize));
            at += LengthSize + bytes.Length;
        }

        return joined;
    }

    /// <summary>Finds the units that stand behind their lengths; null when these do not fit.</summary>
    internal static List<Range>? Split(ReadOnlySpan<byte> packet, int lengthSize)
    {
        var units = new List<Range>();
        for (int at = 0; at < packet.Length; )
        {
            if (packet.Length - at < lengthSize)
                return null;
            uint length = 0;
            foreach (byte part in packet.Slice(at, lengthSize))
                length = length << 8 | part;
            at += lengthSize;
            if (length > packet.Length - at)
                return null;
            units.Add(at..(at + (int)length));
            at += (int)length;
        }

        return units;
    }

    /// <summary>Takes out the bytes that keep start codes out of a unit.</summary>
    internal static byte[] Unescape(ReadOnlySpan<byte> unit)
    {
        var plain = new byte[unit.Length];
        int count = 0,
            zeros = 0;
        foreach (byte one in unit)
        {
            if (zeros >= 2 && one == 3)
            {
                zeros = 0;
                continue;
            }

            zeros = one == 0 ? zeros + 1 : 0;
            plain[count++] = one;
        }

        return plain[..count];
    }
}
