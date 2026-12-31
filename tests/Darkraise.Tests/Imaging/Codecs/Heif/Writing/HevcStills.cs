using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding;

namespace Darkraise.Imaging.Tests.Codecs.Heif.Writing;

// Coded images made of the heic-encode corpus's reference streams.
internal static class HevcStills
{
    // An image showing size of the pictures of these cases, columns a row; they share their parameter sets.
    internal static HeifCodedImage Image(SizeI size, int columns, params string[] cases)
    {
        HeicEncodeCase first = HeicEncodeCorpus.Case(cases[0]);
        return new HeifCodedImage(
            "hvc1",
            "hvcC",
            Configuration(first),
            [.. cases.Select(id => Sample(HeicEncodeCorpus.Case(id)))],
            columns,
            new SizeI(first.CodedWidth, first.CodedHeight),
            size,
            first.Depth,
            first.HasChroma ? 3 : 1
        );
    }

    // The slice NAL unit behind its four-byte length.
    internal static byte[] Sample(HeicEncodeCase row)
    {
        byte[] slice = HeicEncodeCorpus.Slice(row);
        var sample = new byte[4 + slice.Length];
        BinaryPrimitives.WriteInt32BigEndian(sample, slice.Length);
        slice.CopyTo(sample, 4);
        return sample;
    }

    // The HEVCDecoderConfigurationRecord of ISO/IEC 14496-15 8.3.3.1 for the case's parameter sets.
    private static byte[] Configuration(HeicEncodeCase row)
    {
        IReadOnlyList<byte[]> units = HeicEncodeCorpus.Units(row);
        ReadOnlySpan<byte> sps = HevcNalUnit.Parse(units[1]).Rbsp;
        int subLayers = ((sps[0] >> 1) & 7) + 1;
        int nested = sps[0] & 1;
        List<byte> record =
        [
            1,
            .. sps[1..13], // general_profile_space to general_level_idc
            0xF0,
            0, // min_spatial_segmentation_idc
            0xFC, // parallelismType
            (byte)(0xFC | (row.HasChroma ? 1 : 0)),
            (byte)(0xF8 | (row.Depth - 8)),
            (byte)(0xF8 | (row.Depth - 8)),
            0,
            0, // avgFrameRate
            (byte)((subLayers << 3) | (nested << 2) | 3), // lengthSizeMinusOne 3
            3,
        ];
        foreach (byte[] unit in units.Take(3))
        {
            record.AddRange([(byte)(0x80 | ((unit[0] >> 1) & 63)), 0, 1, (byte)(unit.Length >> 8), (byte)unit.Length]);
            record.AddRange(unit);
        }

        return [.. record];
    }
}
