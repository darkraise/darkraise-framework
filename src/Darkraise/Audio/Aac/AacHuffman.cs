using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>A set of codes, in which a shorter one is always lower than a longer one.</summary>
internal sealed class AacHuffman
{
    private const int FastBits = 9;

    private readonly byte[] _counts;
    private readonly short[] _values;
    private readonly int[] _ends;
    private readonly int[] _shifts;

    // The value times 16 and the length of the code that begins with these bits; 0 when it is longer.
    private readonly short[] _fast = new short[1 << FastBits];

    internal AacHuffman(ReadOnlySpan<byte> counts, short[] values)
    {
        (_counts, _values) = (counts.ToArray(), values);
        // For each length: behind its last code, aligned to the longest; and what makes a code into an index.
        _ends = new int[counts.Length];
        _shifts = new int[counts.Length];
        int code = 0,
            index = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            int length = i + 1;
            code <<= 1;
            _shifts[i] = index - code;
            for (int j = 0; j < counts[i]; j++, code++, index++)
            {
                if (length <= FastBits)
                    _fast
                        .AsSpan(code << (FastBits - length), 1 << (FastBits - length))
                        .Fill((short)(values[index] << 4 | length));
            }

            _ends[i] = code << (counts.Length - length);
        }
    }

    /// <summary>The code of each value, and how many bits it has.</summary>
    internal (uint[] Codes, byte[] Lengths) List()
    {
        (uint[] codes, byte[] lengths) = (new uint[_values.Length], new byte[_values.Length]);
        int code = 0,
            index = 0;
        for (int i = 0; i < _counts.Length; i++)
        {
            code <<= 1;
            for (int j = 0; j < _counts[i]; j++)
                (codes[_values[index]], lengths[_values[index++]]) = ((uint)code++, (byte)(i + 1));
        }

        return (codes, lengths);
    }

    internal int Read(ref MpegBits bits)
    {
        int at = bits.Position,
            fast = _fast[Peek(ref bits, FastBits)];
        if (fast != 0)
        {
            bits.Position = at + (fast & 15);
            return fast >> 4;
        }

        int most = _ends.Length,
            code = Peek(ref bits, most);
        for (int i = 0; i < most; i++)
        {
            if (code >= _ends[i])
                continue;
            bits.Position = at + i + 1;
            return _values[(code >> (most - i - 1)) + _shifts[i]];
        }

        bits.Position = at + most;
        return _values[^1];
    }

    // The next bits, and zeros behind the end.
    private static int Peek(ref MpegBits bits, int count)
    {
        int at = bits.Position,
            missing = Math.Clamp(at + count - bits.Length, 0, count),
            value = bits.Read(count - missing) << missing;
        bits.Position = at;
        return value;
    }
}
