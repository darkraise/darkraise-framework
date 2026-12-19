using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Metadata.Jxl;

// The writing side of JxlBitReader: bits are written least significant first.
internal sealed class JxlBitWriter
{
    private byte[] _bytes = new byte[256];

    public long Position { get; private set; }

    public void WriteBits(uint value, int count)
    {
        if ((uint)count > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        Reserve(count);
        for (int i = 0; i < count; i++)
        {
            if (((value >> i) & 1) != 0)
            {
                _bytes[Position >> 3] |= (byte)(1 << (int)(Position & 7));
            }

            Position++;
        }
    }

    public void WriteBool(bool value) => WriteBits(value ? 1u : 0u, 1);

    // The first of the four distributions that holds the value, as libjxl's U32Coder chooses.
    public void WriteU32(uint value, JxlU32 d0, JxlU32 d1, JxlU32 d2, JxlU32 d3)
    {
        ReadOnlySpan<JxlU32> distributions = [d0, d1, d2, d3];
        for (int selector = 0; selector < distributions.Length; selector++)
        {
            var d = distributions[selector];
            if (value >= d.Offset && (d.Bits == 32 || value - d.Offset < 1u << d.Bits))
            {
                WriteBits((uint)selector, 2);
                WriteBits(value - d.Offset, d.Bits);
                return;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(value), value, "No distribution of the U32 field holds the value.");
    }

    public void WriteU64(ulong value)
    {
        if (value == 0)
        {
            WriteBits(0, 2);
            return;
        }

        if (value <= 16)
        {
            WriteBits(1, 2);
            WriteBits((uint)(value - 1), 4);
            return;
        }

        if (value <= 272)
        {
            WriteBits(2, 2);
            WriteBits((uint)(value - 17), 8);
            return;
        }

        WriteBits(3, 2);
        WriteBits((uint)(value & 0xFFF), 12);
        value >>= 12;
        for (int shift = 12; value != 0; shift += 8)
        {
            WriteBool(true);
            if (shift == 60)
            {
                WriteBits((uint)value, 4);
                return;
            }

            WriteBits((uint)(value & 0xFF), 8);
            value >>= 8;
        }

        WriteBool(false);
    }

    // Bits [start, end) of a stream, in order.
    public void CopyBits(ReadOnlyMemory<byte> source, long start, long end)
    {
        var reader = new JxlBitReader(source);
        reader.Skip(checked((int)start));
        for (long remaining = end - start; remaining > 0; )
        {
            int count = (int)Math.Min(remaining, 32);
            WriteBits(reader.ReadBits(count), count);
            remaining -= count;
        }
    }

    public void ZeroPadToByte() => Position = (Position + 7) & ~7L;

    public byte[] ToArray() => _bytes.AsSpan(0, (int)((Position + 7) >> 3)).ToArray();

    private void Reserve(int bits)
    {
        long needed = (Position + bits + 7) >> 3;
        if (needed > _bytes.Length)
        {
            Array.Resize(ref _bytes, (int)Math.Max(needed, (long)_bytes.Length * 2));
        }
    }
}
