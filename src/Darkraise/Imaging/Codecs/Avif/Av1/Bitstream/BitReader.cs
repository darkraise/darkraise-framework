// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/bitreader_buffer.c, av1/decoder/decodeframe.c, av1/decoder/obu.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// libaom's aom_read_bit_buffer: bits read most significant first from one OBU's payload. A read past the payload is
// libaom's "Truncated packet" (AOM_CODEC_CORRUPT_FRAME).
internal ref struct BitReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    private long _bitOffset;

    internal readonly long BitOffset => _bitOffset;

    // aom_rb_bytes_read: the bytes the bits read so far touch.
    internal readonly int BytesRead => (int)((_bitOffset + 7) >> 3);

    internal int ReadBit()
    {
        long p = _bitOffset >> 3;
        if (p >= _data.Length)
            throw new MalformedFileException("An AV1 header runs past the end of its OBU.");
        int q = 7 - (int)(_bitOffset & 7);
        _bitOffset++;
        return (_data[(int)p] >> q) & 1;
    }

    internal bool ReadFlag() => ReadBit() != 0;

    // aom_rb_read_literal: up to 31 bits, most significant first.
    internal int ReadLiteral(int bits)
    {
        int value = 0;
        for (int bit = bits - 1; bit >= 0; bit--)
            value |= ReadBit() << bit;
        return value;
    }

    // aom_rb_read_unsigned_literal: up to 32 bits.
    internal uint ReadUnsignedLiteral(int bits)
    {
        uint value = 0;
        for (int bit = bits - 1; bit >= 0; bit--)
            value |= (uint)ReadBit() << bit;
        return value;
    }

    // su(bits): a two's complement value of the given width (aom_rb_read_inv_signed_literal reads bits + 1).
    internal int ReadSigned(int bits)
    {
        int value = ReadLiteral(bits);
        return (value & (1 << (bits - 1))) != 0 ? value - (1 << bits) : value;
    }

    // aom_rb_read_uvlc: uint.MaxValue after 32 leading zeros, which the callers refuse.
    internal uint ReadUvlc()
    {
        int leadingZeros = 0;
        while (leadingZeros < 32 && ReadBit() == 0)
            leadingZeros++;
        if (leadingZeros == 32)
            return uint.MaxValue;
        uint baseValue = (1u << leadingZeros) - 1;
        return baseValue + (uint)ReadLiteral(leadingZeros);
    }

    // ns(n), decodeframe.c rb_read_uniform: a value below n in the fewest bits.
    internal int ReadUniform(int n)
    {
        int l = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)n);
        int m = (1 << l) - n;
        int v = ReadLiteral(l - 1);
        return v < m ? v : (v << 1) - m + ReadBit();
    }

    // obu.c byte_alignment: zero bits up to the byte boundary.
    internal void ByteAlignment()
    {
        while ((_bitOffset & 7) != 0)
        {
            if (ReadBit() != 0)
                throw new MalformedFileException("An AV1 header's byte alignment bits are not all zero.");
        }
    }

    // decodeframe.c av1_check_trailing_bits: a one bit, then zeros to the byte boundary (a whole byte when aligned).
    internal void CheckTrailingBits()
    {
        int bitsBeforeAlignment = 8 - (int)(_bitOffset & 7);
        int trailing = ReadLiteral(bitsBeforeAlignment);
        if (trailing != 1 << (bitsBeforeAlignment - 1))
            throw new MalformedFileException("An AV1 header does not end with its trailing bits.");
    }
}
