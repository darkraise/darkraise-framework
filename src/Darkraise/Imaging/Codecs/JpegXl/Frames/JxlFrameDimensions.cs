// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/frame_dimensions.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// A frame's sizes: in pixels before and after upsampling, in 8x8 blocks, and in groups and DC groups.
internal readonly record struct JxlFrameDimensions(
    long XSize,
    long YSize,
    long XSizeUpsampled,
    long YSizeUpsampled,
    long XSizeUpsampledPadded,
    long YSizeUpsampledPadded,
    long XSizePadded,
    long YSizePadded,
    long XSizeBlocks,
    long YSizeBlocks,
    long XSizeGroups,
    long YSizeGroups,
    long XSizeDcGroups,
    long YSizeDcGroups,
    long NumGroups,
    long NumDcGroups,
    int GroupDim,
    int DcGroupDim
)
{
    public const int BlockDim = 8;
    public const int GroupDimDefault = 256;

    public static JxlFrameDimensions Create(
        long xsize,
        long ysize,
        int groupSizeShift,
        int maxHShift,
        int maxVShift,
        bool modular,
        int upsampling
    )
    {
        int groupDim = (GroupDimDefault >> 1) << groupSizeShift;
        long x = DivCeil(xsize, upsampling);
        long y = DivCeil(ysize, upsampling);
        long xBlocks = DivCeil(x, BlockDim << maxHShift) << maxHShift;
        long yBlocks = DivCeil(y, BlockDim << maxVShift) << maxVShift;
        long xPadded = modular ? x : xBlocks * BlockDim;
        long yPadded = modular ? y : yBlocks * BlockDim;
        long xGroups = DivCeil(x, groupDim);
        long yGroups = DivCeil(y, groupDim);
        long xDcGroups = DivCeil(xBlocks, groupDim);
        long yDcGroups = DivCeil(yBlocks, groupDim);
        return new JxlFrameDimensions(
            x,
            y,
            xsize,
            ysize,
            xPadded * upsampling,
            yPadded * upsampling,
            xPadded,
            yPadded,
            xBlocks,
            yBlocks,
            xGroups,
            yGroups,
            xDcGroups,
            yDcGroups,
            xGroups * yGroups,
            xDcGroups * yDcGroups,
            groupDim,
            groupDim * BlockDim
        );
    }

    internal static long DivCeil(long value, long divisor) => (value + divisor - 1) / divisor;
}
