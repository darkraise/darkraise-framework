// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/bitstream.c, aom/src/aom_integer.c, av1/common/enums.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// OBU_TYPE.
internal static class ObuType
{
    internal const int SequenceHeader = 1;

    internal const int TemporalDelimiter = 2;

    internal const int FrameHeader = 3;

    internal const int TileGroup = 4;

    internal const int Metadata = 5;

    internal const int Frame = 6;

    internal const int RedundantFrameHeader = 7;

    internal const int TileList = 8;

    internal const int Padding = 15;
}

// av1_write_obu_header with no extension (a single operating point) and obu_has_size_field 1, followed by the payload
// size in LEB128 (aom_uleb_encode) and the payload.
internal static class ObuWriter
{
    internal static byte[] Write(int obuType, ReadOnlySpan<byte> payload)
    {
        if (obuType is < 0 or > 15)
            throw new ArgumentOutOfRangeException(nameof(obuType));
        int sizeLength = Leb128Size((uint)payload.Length);
        var obu = new byte[1 + sizeLength + payload.Length];
        obu[0] = (byte)((obuType << 3) | (1 << 1));
        WriteLeb128((uint)payload.Length, obu.AsSpan(1, sizeLength));
        payload.CopyTo(obu.AsSpan(1 + sizeLength));
        return obu;
    }

    // aom_uleb_size_in_bytes.
    internal static int Leb128Size(uint value)
    {
        int size = 0;
        do
        {
            size++;
            value >>= 7;
        } while (value != 0);
        return size;
    }

    // aom_uleb_encode: seven bits per byte, least significant group first, the top bit set while more follow.
    internal static void WriteLeb128(uint value, Span<byte> destination)
    {
        int size = Leb128Size(value);
        if (destination.Length != size)
            throw new ArgumentException($"The LEB128 form of {value} takes {size} bytes.", nameof(destination));
        for (int i = 0; i < size; i++)
        {
            byte b = (byte)(value & 0x7F);
            value >>= 7;
            if (value != 0)
                b |= 0x80;
            destination[i] = b;
        }
    }
}
