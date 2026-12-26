// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/obu_util.c, av1/decoder/obu.c, aom/src/aom_integer.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// One OBU of a temporal unit: its header fields and where its payload lies in the data it was read from.
internal readonly record struct Obu(
    int Type,
    bool HasExtension,
    int TemporalId,
    int SpatialId,
    int PayloadOffset,
    int PayloadLength
)
{
    internal int End => PayloadOffset + PayloadLength;
}

// obu_util.c aom_read_obu_header_and_size for the low-overhead format (section 5) AVIF stores: every OBU carries
// obu_size, as libaom requires outside Annex B.
internal static class ObuReader
{
    private const int MaxLeb128Bytes = 8;

    // The OBU that starts at offset; its payload lies within data, or the OBU is malformed.
    internal static Obu Read(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset >= data.Length)
            throw new MalformedFileException("An AV1 OBU header runs past the end of the data.");
        int header = data[offset];
        if ((header & 0x80) != 0)
            throw new MalformedFileException("An AV1 OBU has its forbidden bit set.");
        int type = (header >> 3) & 15;
        bool hasExtension = (header & 4) != 0;
        bool hasSize = (header & 2) != 0;
        if (!hasSize)
            throw new UnsupportedFormatException("An AV1 OBU has no obu_size field, which only Annex B streams omit.");

        int at = offset + 1;
        int temporalId = 0;
        int spatialId = 0;
        if (hasExtension)
        {
            if (at >= data.Length)
                throw new MalformedFileException("An AV1 OBU extension header runs past the end of the data.");
            temporalId = data[at] >> 5;
            spatialId = (data[at] >> 3) & 3;
            at++;
        }

        ulong size = ReadLeb128(data, ref at);
        if (size > (ulong)(data.Length - at))
            throw new MalformedFileException("An AV1 OBU's payload runs past the end of the data.");
        return new Obu(type, hasExtension, temporalId, spatialId, at, (int)size);
    }

    // obu.c is_obu_in_current_operating_point: OBUs without an extension belong to every operating point.
    internal static bool InOperatingPoint(in Obu obu, int operatingPointIdc) =>
        operatingPointIdc == 0
        || !obu.HasExtension
        || (((operatingPointIdc >> obu.TemporalId) & 1) != 0 && ((operatingPointIdc >> (obu.SpatialId + 8)) & 1) != 0);

    // obu.c: the bytes after what a reader consumed are zero padding.
    internal static void CheckPadding(ReadOnlySpan<byte> payload, int consumed)
    {
        if (consumed > payload.Length)
            throw new MalformedFileException("An AV1 OBU's contents run past its payload.");
        if (payload[consumed..].ContainsAnyExcept((byte)0))
            throw new MalformedFileException("An AV1 OBU's payload has nonzero bytes after its contents.");
    }

    // aom_uleb_decode, bounded to a 32-bit value as read_obu_size requires.
    private static ulong ReadLeb128(ReadOnlySpan<byte> data, ref int at)
    {
        ulong value = 0;
        for (int i = 0; i < MaxLeb128Bytes; i++)
        {
            if (at >= data.Length)
                throw new MalformedFileException("An AV1 OBU size runs past the end of the data.");
            byte b = data[at++];
            value |= (ulong)(b & 0x7F) << (7 * i);
            if ((b & 0x80) == 0)
            {
                if (value > uint.MaxValue)
                    throw new MalformedFileException("An AV1 OBU size is larger than 32 bits.");
                return value;
            }
        }

        throw new MalformedFileException("An AV1 OBU size is longer than eight bytes.");
    }
}
