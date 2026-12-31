// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/modular_image.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// One plane of integer samples, Width x Height in row order without padding. Shifts are the subsampling the decoder
// derives for the channel; a palette's own channel has -1 for both.
internal sealed record JxlEncodeChannel(int Width, int Height, int HShift, int VShift, int[] Samples)
{
    public Span<int> Row(int y) => Samples.AsSpan(y * Width, Width);
}

// A transform as the bitstream signals it, applied first to last by the encoder. The meaning of the members is
// JxlTransform's; those a transform does not use are 0.
internal readonly record struct JxlEncodeTransform(
    JxlTransformId Id,
    int BeginC,
    int RctType = 0,
    int NumC = 0,
    int NbColors = 0,
    int NbDeltas = 0,
    JxlPredictor Predictor = JxlPredictor.Zero
);

// A modular image under construction: its channels, meta channels first, and the transforms already applied to them.
// The stream that holds it owns the sample arrays and may overwrite them.
internal sealed class JxlEncodeImage(int width, int height, int bitDepth)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public int BitDepth { get; } = bitDepth;

    public int MetaChannels { get; set; }

    public List<JxlEncodeChannel> Channels { get; } = [];

    public List<JxlEncodeTransform> Transforms { get; } = [];
}
