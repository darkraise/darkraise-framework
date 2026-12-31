using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc;

// One decoded picture (D3): its planes at the coded size, row-major with stride the plane's width, one depth per
// channel type; Cb and Cr are null for 4:0:0. The conformance window is in luma samples and is not applied.
internal sealed class HevcPicture
{
    internal HevcPicture(HevcSps sps)
        : this(sps, AllocationHook.Allocate<ushort>((long)sps.Width * sps.Height), AllocateChroma(sps), AllocateChroma(sps)) { }

    // A picture in planes made elsewhere, which may be longer.
    internal HevcPicture(HevcSps sps, ushort[] y, ushort[]? cb, ushort[]? cr)
    {
        Sps = sps;
        Width = sps.Width;
        Height = sps.Height;
        ChromaFormatIdc = sps.ChromaFormatIdc;
        BitDepthLuma = sps.BitDepthLuma;
        BitDepthChroma = sps.BitDepthChroma;
        CropLeft = sps.CropLeft;
        CropRight = sps.CropRight;
        CropTop = sps.CropTop;
        CropBottom = sps.CropBottom;
        ChromaWidth = sps.ChromaFormatIdc == 0 ? 0 : Width / sps.SubWidthC;
        ChromaHeight = sps.ChromaFormatIdc == 0 ? 0 : Height / sps.SubHeightC;
        (Y, Cb, Cr) = (y, cb, cr);
    }

    private static ushort[]? AllocateChroma(HevcSps sps) =>
        sps.ChromaFormatIdc == 0
            ? null
            : AllocationHook.Allocate<ushort>((long)(sps.Width / sps.SubWidthC) * (sps.Height / sps.SubHeightC));

    // What P and B slices keep of the picture's motion and read of their references'; null in an image, which has none.
    internal HevcMotionField? Motion { get; init; }

    // PicOrderCntVal.
    internal int Order { get; init; }

    // The SPS the picture was decoded under: its VUI describes the picture's colour.
    internal HevcSps Sps { get; }

    internal int Width { get; }

    internal int Height { get; }

    internal int ChromaFormatIdc { get; }

    internal int ChromaWidth { get; }

    internal int ChromaHeight { get; }

    internal int BitDepthLuma { get; }

    internal int BitDepthChroma { get; }

    internal int CropLeft { get; }

    internal int CropRight { get; }

    internal int CropTop { get; }

    internal int CropBottom { get; }

    internal ushort[] Y { get; }

    internal ushort[]? Cb { get; }

    internal ushort[]? Cr { get; }

    // The decoded picture hash SEI of the picture's access unit, if it has one.
    internal HevcPictureHash? Hash { get; set; }

    // The bytes a picture of the SPS's size holds.
    internal static long Bytes(HevcSps sps)
    {
        long luma = (long)sps.Width * sps.Height;
        long chroma = sps.ChromaFormatIdc == 0 ? 0 : luma / (sps.SubWidthC * sps.SubHeightC);
        return 2 * (luma + (2 * chroma));
    }

    internal ushort[] Plane(int cIdx) =>
        cIdx switch
        {
            0 => Y,
            1 => Cb ?? throw new InvalidOperationException("A 4:0:0 picture has no Cb plane."),
            _ => Cr ?? throw new InvalidOperationException("A 4:0:0 picture has no Cr plane."),
        };
}
