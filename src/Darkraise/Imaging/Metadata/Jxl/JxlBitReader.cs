using System.Numerics;

namespace Darkraise.Imaging.Metadata.Jxl;

// A JPEG XL bit reader (ISO/IEC 18181-1 §B): bits are read least significant first. A peek past the end of the data
// sees zeros; consuming a bit past the end is a truncated stream.
internal sealed class JxlBitReader(ReadOnlyMemory<byte> data)
{
    private readonly ReadOnlyMemory<byte> _data = data;

    public long Position { get; private set; }

    public long Length => (long)_data.Length * 8;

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

    public uint ReadBits(int count)
    {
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

    public static int CeilLog2Nonzero(uint value) => value == 1 ? 0 : 32 - BitOperations.LeadingZeroCount(value - 1);
}

// One distribution of a U32 field: a fixed value, or Bits bits added to Offset.
internal readonly record struct JxlU32(uint Offset, int Bits)
{
    public static JxlU32 Val(uint value) => new(value, 0);

    public static JxlU32 BitsOffset(int bits, uint offset) => new(offset, bits);
}
