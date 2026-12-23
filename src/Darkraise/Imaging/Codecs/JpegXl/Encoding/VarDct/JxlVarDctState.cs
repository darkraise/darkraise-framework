// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/ac_context.h, compressed_dc.cc, frame_dimensions.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// Everything a VarDCT frame is written from. The lossy pipeline fills it stage by stage and the JPEG path fills it at
// once; JxlVarDctWriter only reads it. Block arrays have XBlocks x YBlocks entries, tile arrays one per 8x8 blocks, all
// in row order without padding. Channels are X, Y, B, or Cb, Y, Cr for a recompressed JPEG.
internal sealed class JxlVarDctState
{
    public JxlVarDctState(JxlFrameHeader header, JxlFrameDimensions dimensions)
    {
        Header = header;
        Dimensions = dimensions;
        XBlocks = (int)dimensions.XSizeBlocks;
        YBlocks = (int)dimensions.YSizeBlocks;
        TilesX = (XBlocks + 7) >> 3;
        TilesY = (YBlocks + 7) >> 3;
        Strategy = new byte[XBlocks * YBlocks];
        QuantField = new int[XBlocks * YBlocks];
        EpfSharpness = new byte[XBlocks * YBlocks];
        YToX = new sbyte[TilesX * TilesY];
        YToB = new sbyte[TilesX * TilesY];
        Coefficients = new int[dimensions.NumGroups][][];
    }

    public JxlFrameHeader Header { get; }

    public JxlFrameDimensions Dimensions { get; }

    public int XBlocks { get; }

    public int YBlocks { get; }

    public int TilesX { get; }

    public int TilesY { get; }

    // The JxlAcStrategyType of the transform over a block, times two, plus one on the transform's first block.
    public byte[] Strategy { get; }

    // 1 to 256. The value at a transform's first block counts; after QuantizeGroup its other blocks may hold an older one.
    public int[] QuantField { get; }

    // 0 to 7.
    public byte[] EpfSharpness { get; }

    public sbyte[] YToX { get; }

    public sbyte[] YToB { get; }

    // The Quantizer's two header fields.
    public int GlobalScale { get; set; }

    public int QuantDc { get; set; }

    // The DC of each channel, quantised to JxlEncoderParameters.ExtraDcPrecision bits below the step, one value per block
    // of the channel's own size.
    public int[][] Dc { get; } =
    [
        [],
        [],
        [],
    ];

    // Quantised coefficients by group, then channel: 64 per block, the transforms of the group in block order and each
    // transform's in its natural layout, DC positions 0. A subsampled channel's blocks follow one another without gaps;
    // what is past the end of its array counts as 0.
    public int[][][] Coefficients { get; }

    public JxlBlockContexts BlockContexts { get; set; } = JxlBlockContexts.Default;

    // The tables that are not the library's, by table number: a recompressed JPEG's.
    public Dictionary<int, JxlQuantEncoding> QuantTables { get; } = [];

    // The DC quantisation steps, X, Y and B, when they are not the default: q / 2040 for the DC entry q of a JPEG's table.
    // The header holds them as half floats, so whatever divides by a step uses the value WriteF16 leaves of it.
    public float[]? DcQuant { get; set; }

    // BlockGroupRect: the blocks of a group.
    public JxlBlockRect GroupBlocks(int group) => Blocks(group, (int)Dimensions.XSizeGroups, Dimensions.GroupDim >> 3);

    // DCGroupRect: the blocks of a DC group.
    public JxlBlockRect DcGroupBlocks(int dcGroup) => Blocks(dcGroup, (int)Dimensions.XSizeDcGroups, Dimensions.GroupDim);

    private JxlBlockRect Blocks(int index, int columns, int side)
    {
        int x = index % columns * side;
        int y = index / columns * side;
        return new JxlBlockRect(x, y, Math.Min(side, XBlocks - x), Math.Min(side, YBlocks - y));
    }
}

// A rectangle of the frame, in blocks.
internal readonly record struct JxlBlockRect(int X, int Y, int Width, int Height);

// The block context map to signal, JxlBlockContextMap before it is written. Map is indexed as the decoder indexes it:
// by channel, then coefficient order, then quant-field bucket, then DC bucket.
internal sealed record JxlBlockContexts(int[][] DcThresholds, uint[] QuantFieldThresholds, byte[] Map, int Count)
{
    // Empty Map: the library's default map is signalled.
    public static JxlBlockContexts Default { get; } =
        new(
            [
                [],
                [],
                [],
            ],
            [],
            [],
            15
        );

    private static JxlBlockContextMap Library { get; } = JxlBlockContextMap.Default;

    // The contexts of a frame's coefficients: the counts of non-zeros first, then each block context's coefficients.
    public int AcContexts => Count * (JxlBlockContextMap.NonZeroBuckets + JxlBlockContextMap.ZeroDensityContextCount);

    // A block's DC bucket from the quantised DC of its three channels.
    public int DcBucket(int x, int y, int b)
    {
        int bucket = Above(DcThresholds[0], x);
        bucket = (bucket * (DcThresholds[2].Length + 1)) + Above(DcThresholds[2], b);
        return (bucket * (DcThresholds[1].Length + 1)) + Above(DcThresholds[1], y);
    }

    public int Context(int dcBucket, int quantField, int order, int channel)
    {
        if (Map.Length == 0)
        {
            return Library.Context(dcBucket, quantField, order, channel);
        }

        int quantBucket = 0;
        foreach (uint threshold in QuantFieldThresholds)
        {
            quantBucket += quantField > threshold ? 1 : 0;
        }

        int dcBuckets = (DcThresholds[0].Length + 1) * (DcThresholds[1].Length + 1) * (DcThresholds[2].Length + 1);
        int index = ((channel < 2 ? channel ^ 1 : 2) * JxlCoeffOrder.NumOrders) + order;
        return Map[(((index * (QuantFieldThresholds.Length + 1)) + quantBucket) * dcBuckets) + dcBucket];
    }

    public int NonZeroContext(int nonZeros, int blockContext) =>
        ((nonZeros < 8 ? nonZeros : 4 + (Math.Min(nonZeros, 64) / 2)) * Count) + blockContext;

    public int ZeroDensityOffset(int blockContext) =>
        (Count * JxlBlockContextMap.NonZeroBuckets) + (JxlBlockContextMap.ZeroDensityContextCount * blockContext);

    private static int Above(int[] thresholds, int value)
    {
        int bucket = 0;
        foreach (int threshold in thresholds)
        {
            bucket += value > threshold ? 1 : 0;
        }

        return bucket;
    }
}
