using System.Numerics;

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// A JPEG XL bit reader (ISO/IEC 18181-1 §B): bits are read least significant first. A peek past the bytes read so far
// sees zeros; consuming a bit past the end is a truncated stream. Over a fetch, bytes are read only as far as the bits
// consumed reach, so a header read never touches the frame that follows it.
internal sealed class JxlBitReader
{
    private readonly JxlFetch? _fetch;
    private readonly long _total;
    private byte[]? _buffer;
    private ReadOnlyMemory<byte> _data;

    public JxlBitReader(ReadOnlyMemory<byte> data)
    {
        _data = data;
        _total = data.Length;
    }

    public JxlBitReader(long length, JxlFetch fetch)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentNullException.ThrowIfNull(fetch);
        _total = Math.Min(length, Array.MaxLength);
        _fetch = fetch;
    }

    public long Position { get; private set; }

    public long Length => _total * 8;

    public uint Peek(int count)
    {
        if ((uint)count > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (count == 0)
        {
            return 0;
        }

        var span = _data.Span;
        long first = Position >> 3;
        ulong window = 0;
        for (int i = 0; i < 5 && first + i < span.Length; i++)
        {
            window |= (ulong)span[(int)(first + i)] << (8 * i);
        }

        return (uint)((window >> (int)(Position & 7)) & ((1UL << count) - 1));
    }

    public void Skip(int count)
    {
        if (Position + count > Length)
        {
            throw new MalformedFileException($"The JPEG XL stream ends at bit {Length}, before bit {Position + count}.");
        }

        Position += count;
    }

    // A code of a fixed prefix-code table laid out as (length, value) pairs and indexed by the next `bits` bits. The
    // lookup is repeated with more bytes while the code reaches past those read: a code no longer than the bits read
    // depends on them alone.
    public byte ReadTableCode(ReadOnlySpan<byte> table, int bits)
    {
        while (true)
        {
            int index = (int)Peek(bits);
            int length = table[2 * index];
            long end = Position + length;
            if (end <= (long)_data.Length * 8 || _data.Length == _total)
            {
                Skip(length);
                return table[(2 * index) + 1];
            }

            Need(end);
        }
    }

    public uint ReadBits(int count)
    {
        Need(Position + count);
        uint value = Peek(count);
        Skip(count);
        return value;
    }

    public bool ReadBool() => ReadBits(1) != 0;

    // U32(d0, d1, d2, d3): a 2-bit selector picks the distribution.
    public uint ReadU32(JxlU32 d0, JxlU32 d1, JxlU32 d2, JxlU32 d3)
    {
        var chosen = ReadBits(2) switch
        {
            0 => d0,
            1 => d1,
            2 => d2,
            _ => d3,
        };
        return chosen.Offset + ReadBits(chosen.Bits);
    }

    public ulong ReadU64()
    {
        switch (ReadBits(2))
        {
            case 0:
                return 0;
            case 1:
                return 1 + ReadBits(4);
            case 2:
                return 17 + ReadBits(8);
        }

        ulong value = ReadBits(12);
        for (int shift = 12; ReadBool(); shift += 8)
        {
            if (shift == 60)
            {
                return value | ((ulong)ReadBits(4) << 60);
            }

            value |= (ulong)ReadBits(8) << shift;
        }

        return value;
    }

    // ZeroPadToByte: the padding bits must be zero.
    public void JumpToByteBoundary()
    {
        int remainder = (int)(Position & 7);
        if (remainder != 0 && ReadBits(8 - remainder) != 0)
        {
            throw new MalformedFileException($"The JPEG XL stream has nonzero padding before byte {Position >> 3}.");
        }
    }

    // Reads the bytes that hold bits up to `end`, within the stream.
    private void Need(long end)
    {
        long bytes = Math.Min(_total, (end + 7) >> 3);
        if (_fetch is null || bytes <= _data.Length)
        {
            return;
        }

        int have = _data.Length;
        if (_buffer is null || bytes > _buffer.Length)
        {
            var grown = new byte[Math.Min(_total, Math.Max(bytes, Math.Max(64L, (long)have * 2)))];
            _data.Span.CopyTo(grown);
            _buffer = grown;
        }

        _fetch(have, _buffer.AsSpan(have, (int)bytes - have));
        _data = _buffer.AsMemory(0, (int)bytes);
    }

    public static int CeilLog2Nonzero(uint value) => value == 1 ? 0 : 32 - BitOperations.LeadingZeroCount(value - 1);
}

// Fills destination with the codestream's bytes from offset on.
internal delegate void JxlFetch(long offset, Span<byte> destination);

// One distribution of a U32 field: a fixed value, or Bits bits added to Offset.
internal readonly record struct JxlU32(uint Offset, int Bits)
{
    public static JxlU32 Val(uint value) => new(value, 0);

    public static JxlU32 BitsOffset(int bits, uint offset) => new(offset, bits);
}
