namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// One picture to code, as a view of planes that may hold a larger one, so a grid's tiles need no copy. Width and Height
// are what a decoder gives: even, 2 or more, and, each rounded up to a multiple of eight, at most HevcLevels.MaxSide a
// side and HevcLevels.MaxSamples together. The view holds the top left SourceWidth x SourceHeight samples, both even and
// at least 2; the rest of the picture repeats their last column and row. Offsets and strides are in samples of their
// plane. Every sample is below 1 << BitDepth. Cb and Cr are both null for 4:0:0. The encoder reads the arrays during
// Encode only and never writes them.
internal sealed record HevcEncoderInput(
    int Width,
    int Height,
    int SourceWidth,
    int SourceHeight,
    ushort[] Y,
    int YOffset,
    int YStride,
    ushort[]? Cb,
    ushort[]? Cr,
    int ChromaOffset,
    int ChromaStride
)
{
    // A picture whose planes hold it alone, without padding.
    internal static HevcEncoderInput Whole(int width, int height, ushort[] y, ushort[]? cb, ushort[]? cr) =>
        new(width, height, width, height, y, 0, width, cb, cr, 0, width / 2);
}
