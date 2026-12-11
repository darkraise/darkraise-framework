// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/bitwriter_buffer.c, aom_dsp/bitwriter_buffer.h, av1/encoder/bitstream.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// libaom's aom_write_bit_buffer: bits written most significant first into a buffer that grows as needed.
internal sealed class BitWriter
{
    private byte[] _buffer = new byte[64];

    private int _bitOffset;

    internal int BitOffset => _bitOffset;

    internal bool IsByteAligned => _bitOffset % 8 == 0;

    internal int BytesWritten => (_bitOffset / 8) + (_bitOffset % 8 > 0 ? 1 : 0);

    internal void WriteBit(bool bit) => WriteBit(bit ? 1 : 0);

    internal void WriteBit(int bit)
    {
        int p = _bitOffset / 8;
        int q = 7 - (_bitOffset % 8);
        if (q == 7)
        {
            if (p == _buffer.Length)
                Array.Resize(ref _buffer, _buffer.Length * 2);
            _buffer[p] = (byte)(bit << q);
        }
        else
        {
            _buffer[p] = (byte)((_buffer[p] & ~(1 << q)) | (bit << q));
        }

        _bitOffset++;
    }

    // aom_wb_write_literal: the low bits of data, most significant first.
    internal void WriteLiteral(int data, int bits)
    {
        if (bits is < 0 or > 31)
            throw new ArgumentOutOfRangeException(nameof(bits));
        for (int bit = bits - 1; bit >= 0; bit--)
            WriteBit((data >> bit) & 1);
    }

    internal void WriteUnsignedLiteral(uint data, int bits)
    {
        if (bits is < 0 or > 32)
            throw new ArgumentOutOfRangeException(nameof(bits));
        for (int bit = bits - 1; bit >= 0; bit--)
            WriteBit((int)((data >> bit) & 1));
    }

    // bitstream.c add_trailing_bits: a one bit, then zeros to the byte boundary (a whole 0x80 byte when aligned).
    internal void AddTrailingBits()
    {
        if (IsByteAligned)
            WriteLiteral(0x80, 8);
        else
            WriteBit(1);
    }

    internal byte[] ToArray() => _buffer.AsSpan(0, BytesWritten).ToArray();
}
