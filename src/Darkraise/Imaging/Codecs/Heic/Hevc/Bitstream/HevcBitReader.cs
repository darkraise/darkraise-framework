namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// The syntax elements a header parse read, by NAL unit, under the reference decoder's trace names; tests compare them
// with the values conformance/hevc's cases.json records.
internal sealed class HevcSyntaxTrace
{
    internal List<(string Kind, List<(string Name, long Value)> Elements)> Sections { get; } = [];

    internal void Begin(string kind) => Sections.Add((kind, []));

    internal void Add(string name, long value)
    {
        if (Sections.Count > 0)
            Sections[^1].Elements.Add((name, value));
    }
}

// H.265 7.2's descriptors over one RBSP, most significant bit first. A read past the RBSP is malformed.
internal ref struct HevcBitReader
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly HevcSyntaxTrace? _trace;

    // The position of the RBSP's last one bit, found once so more_rbsp_data() is constant time; -1 for no one bit.
    private readonly long _stopBit;
    private long _position;

    internal HevcBitReader(ReadOnlySpan<byte> data, HevcSyntaxTrace? trace)
    {
        _data = data;
        _trace = trace;
        int last = data.Length - 1;
        while (last >= 0 && data[last] == 0)
            last--;
        _stopBit = last < 0 ? -1 : (last * 8L) + 7 - System.Numerics.BitOperations.TrailingZeroCount(data[last]);
    }

    internal readonly long Position => _position;

    internal readonly long BitsLeft => (_data.Length * 8L) - _position;

    internal readonly bool ByteAligned => (_position & 7) == 0;

    internal int ReadBit()
    {
        long p = _position >> 3;
        if (p >= _data.Length)
            throw new MalformedFileException("An HEVC header runs past the end of its NAL unit.");
        int bit = (_data[(int)p] >> (7 - (int)(_position & 7))) & 1;
        _position++;
        return bit;
    }

    // Up to 32 bits.
    internal uint ReadBits(int count)
    {
        uint value = 0;
        for (int i = 0; i < count; i++)
            value = (value << 1) | (uint)ReadBit();
        return value;
    }

    internal void SkipBits(long count)
    {
        if (count > BitsLeft)
            throw new MalformedFileException("An HEVC header runs past the end of its NAL unit.");
        _position += count;
    }

    // u(n), f(n)
    internal uint U(int count, string name)
    {
        uint value = ReadBits(count);
        _trace?.Add(name, value);
        return value;
    }

    internal bool Flag(string name) => U(1, name) != 0;

    // ue(v), 9.2: at most 31 leading zeros, so values up to 2^32 - 2.
    internal uint Ue(string name)
    {
        int leadingZeros = 0;
        while (ReadBit() == 0)
        {
            if (++leadingZeros > 31)
                throw new MalformedFileException($"The HEVC {name} code is longer than 32 bits.");
        }

        uint value = (uint)((1L << leadingZeros) - 1 + ReadBits(leadingZeros));
        _trace?.Add(name, value);
        return value;
    }

    // se(v), 9.2.2
    internal int Se(string name)
    {
        int leadingZeros = 0;
        while (ReadBit() == 0)
        {
            if (++leadingZeros > 31)
                throw new MalformedFileException($"The HEVC {name} code is longer than 32 bits.");
        }

        long k = (1L << leadingZeros) - 1 + ReadBits(leadingZeros);
        int value = (k & 1) != 0 ? (int)((k + 1) / 2) : (int)-(k / 2);
        _trace?.Add(name, value);
        return value;
    }

    // 7.2 more_rbsp_data(): bits remain before the RBSP's last one bit, its rbsp_stop_one_bit.
    internal readonly bool MoreRbspData() => _position < _stopBit;

    // rbsp_trailing_bits(): the stop bit, then zero bits to the end (trailing zero bytes are tolerated).
    internal void RbspTrailingBits(string what)
    {
        if (BitsLeft <= 0 || ReadBit() != 1)
            throw new MalformedFileException($"An HEVC {what} does not end with its stop bit.");
        while (BitsLeft > 0)
        {
            if (ReadBit() != 0)
                throw new MalformedFileException($"An HEVC {what} has data after its stop bit.");
        }
    }

    // byte_alignment(), 7.3.2.12: a one bit, then zero bits to the byte boundary.
    internal void ByteAlignment(string what)
    {
        if (ReadBit() != 1)
            throw new MalformedFileException($"An HEVC {what}'s byte alignment does not start with a one bit.");
        while (!ByteAligned)
        {
            if (ReadBit() != 0)
                throw new MalformedFileException($"An HEVC {what}'s byte alignment bits are not all zero.");
        }
    }
}
