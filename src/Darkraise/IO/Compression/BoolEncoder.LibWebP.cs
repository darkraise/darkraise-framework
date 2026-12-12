// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/utils/bit_writer_utils.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.IO.Compression;

// libwebp's VP8BitWriter is this coder in another state form: it keeps range - 1 and holds back 0xff bytes until it
// knows whether a carry reaches them, where this one propagates the carry into bytes already produced. The bytes are
// the same, so WriteBool and WriteLiteral write VP8PutBit's and VP8PutBits' bytes; only VP8PutSignedBits and
// VP8BitWriterFinish, which ends the partition differently from Flush, are ported here.
internal sealed partial class BoolEncoder
{
    // VP8PutSignedBits: a non-zero flag, then the magnitude shifted left over the sign bit, in bits + 1 bits.
    public void WriteSignedLibWebP(int value, int bits)
    {
        WriteBool(value != 0, 128);
        if (value == 0)
            return;
        WriteLiteral(value < 0 ? ((uint)-value << 1) | 1 : (uint)value << 1, bits + 1);
    }

    // VP8BitWriterFinish: 9 - nb_bits zero bits at probability 128, then a Flush with nb_bits forced to 0, which writes
    // the bits libwebp still holds above the window (8 + nb_bits of them, 1 to 8) as one byte, low-aligned. libwebp's
    // nb_bits is -8 before the first shift and ((shifts - 1) mod 8) - 7 after it; _bitCount is 24 - shifts until the
    // first byte and 8 - (shifts mod 8) after it, and the 24 - _bitCount bits above the window here hold libwebp's
    // as their low end, under whole bytes libwebp has already written.
    public void FinishLibWebP()
    {
        if (_flushed)
            throw new InvalidOperationException("The boolean encoder has been flushed.");
        WriteLiteral(0, 9 - (_bitCount == 24 ? -8 : LibWebPHeldBits() - 8));
        _flushed = true;

        int held = LibWebPHeldBits();
        if ((_bottom & (1u << (32 - _bitCount))) != 0)
            AddOneToOutput();
        for (int top = 24 - _bitCount; top > held; top -= 8)
            _partition.Add((byte)(_bottom >> top));
        _partition.Add((byte)((_bottom >> 8) & ((1u << held) - 1)));

        Span<byte> destination = _output.GetSpan(_partition.Count);
        for (int i = 0; i < _partition.Count; i++)
            destination[i] = _partition[i];
        _output.Advance(_partition.Count);
    }

    // The bytes produced so far, VP8BitWriterPos's whole bytes counting the 0xff run libwebp holds back; a later carry
    // can still change the last of them.
    public int ByteCountLibWebP => _partition.Count;

    // 8 + libwebp's nb_bits once a bit has been shifted out: ((shifts - 1) mod 8) + 1.
    private int LibWebPHeldBits() => ((((8 - (_bitCount & 7)) & 7) + 7) & 7) + 1;
}
