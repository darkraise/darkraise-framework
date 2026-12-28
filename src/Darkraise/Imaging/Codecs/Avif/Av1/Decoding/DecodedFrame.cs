using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// A decoded frame with what later frames take from it: the CDFs it ended with, its motion (null for one without) and
// its segments (null where all are 0).
internal sealed record DecodedFrame(
    Av1Picture Picture,
    FrameHeader Header,
    FrameContext Context,
    MotionField? Motion,
    byte[]? Segments
)
{
    internal bool IsScaled(FrameHeader header) => Picture.Y.Width != header.FrameWidth || Picture.Y.Height != header.FrameHeight;
}

// What an inter frame is decoded from: the frames of its seven references, the segments of its primary reference and
// the motion led through it.
internal sealed class FrameReferences
{
    // The scales of a reference of another size: 14 bits behind the point, and the steps from sample to sample 10.
    private const int ScaleBits = 14;

    // quant_dist_weight and quant_dist_lookup_table.
    private static ReadOnlySpan<byte> DistanceWeights => [2, 3, 2, 5, 2, 7];

    private static ReadOnlySpan<byte> DistanceShares => [9, 7, 11, 5, 12, 4, 13, 3];

    private readonly SequenceHeader _sequence;
    private readonly FrameHeader _header;

    internal FrameReferences(SequenceHeader sequence, FrameHeader header, DecodedFrame[] frames, byte[]? segments)
    {
        _sequence = sequence;
        _header = header;
        Frames = frames;
        Segments = segments;
        Motion = header.UseRefFrameMvs ? MotionField.Project(sequence, header, frames) : null;
    }

    internal DecodedFrame[] Frames { get; }

    internal byte[]? Segments { get; }

    internal ProjectedMotion? Motion { get; }

    // av1_setup_scale_factors_for_frame.
    internal (int ScaleX, int ScaleY) Scale(int reference)
    {
        Av1Plane plane = Frames[reference].Picture.Y;
        return (
            ((plane.Width << ScaleBits) + (_header.FrameWidth >> 1)) / _header.FrameWidth,
            ((plane.Height << ScaleBits) + (_header.FrameHeight >> 1)) / _header.FrameHeight
        );
    }

    // av1_dist_wtd_comp_weight_assign: the sixteenths of the first of two predictions, by how far their frames are.
    internal int DistanceShare(int first, int second)
    {
        int d1 = Distance(first);
        int d0 = Distance(second);
        int order = d0 <= d1 ? 1 : 0;
        int k = 0;
        for (; k < 3; k++)
        {
            int a = d0 * DistanceWeights[2 * k + order];
            int b = d1 * DistanceWeights[2 * k + 1 - order];
            if (order == 0 ? a < b : a > b)
                break;
        }

        return DistanceShares[2 * k + order];
    }

    private int Distance(int reference) =>
        Math.Min(
            Math.Abs(FrameHeaderReader.OrderDistance(_sequence, _header.ReferenceOrderHints[reference], _header.OrderHint)),
            31
        );
}
