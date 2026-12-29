using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>What the vectors of a picture cost.</summary>
internal sealed class HevcVectorCosts
{
    private const int Most = 8 * VectorSearch.Furthest + 8;

    // By how far one is from what is expected, along one axis, in quarters of a pixel; in 1/512 of a bit.
    private readonly ushort[] _costs = new ushort[Most];

    internal HevcVectorCosts(HevcBlockSyntax syntax, byte[] contexts)
    {
        long none = Of(0);
        for (int value = 0; value < Most; value++)
            _costs[value] = (ushort)((Of(value) - none / 2) >> HevcBitCounter.FractionBits - 9);

        long Of(int value)
        {
            var counter = new HevcBitCounter(contexts, false);
            syntax.Vector(ref counter, 0, 0, new HevcVector((short)value, 0), false);
            return counter.Bits;
        }
    }

    internal int Of(int across, int down) =>
        _costs[Math.Min(Math.Abs(across), Most - 1)] + _costs[Math.Min(Math.Abs(down), Most - 1)];
}

/// <summary>Finds vectors as HEVC has them: in quarters of a pixel. As for the other codecs they are told in eighths.</summary>
internal sealed class HevcVectorSearch(HevcVectorCosts costs, int bits) : VectorSearch
{
    private const int Before = 3,
        Taps = 8;

    private readonly short[] _between = new short[(64 + Taps) * Stride];
    private readonly short[] _first = new short[64 * Stride];
    private readonly short[] _second = new short[64 * Stride];

    /// <inheritdoc/>
    internal override void Make(PaddedPlane plane, Vector vector, int filter, ushort[] to, bool isSecond)
    {
        Interpolate(plane, vector, _first);
        HevcMotionSimd.Store(_first, Stride, to, Stride, Width, Height, bits);
    }

    /// <summary>Makes the block from two pictures.</summary>
    internal void MakeBoth(PaddedPlane first, Vector vector0, PaddedPlane second, Vector vector1, ushort[] to)
    {
        Interpolate(first, vector0, _first);
        Interpolate(second, vector1, _second);
        HevcMotionSimd.Average(_first, _second, Stride, to, Stride, Width, Height, bits);
    }

    private void Interpolate(PaddedPlane plane, Vector vector, short[] to)
    {
        int across = vector.X >> 1 & 3,
            down = vector.Y >> 1 & 3,
            stride = plane.Stride,
            at = plane.PlaceOf(X + (vector.X >> 3), Y + (vector.Y >> 3));
        ReadOnlySpan<ushort> samples = plane.Samples;
        if (across == 0 && down == 0)
            HevcMotionSimd.Widen(samples[at..], stride, to, Stride, Width, Height, 14 - bits);
        else if (down == 0)
            HevcMotionSimd.Filter(
                samples[(at - Before)..],
                stride,
                1,
                to,
                Stride,
                Width,
                Height,
                HevcInterPredictor.LumaTaps(across),
                bits - 8
            );
        else if (across == 0)
            HevcMotionSimd.Filter(
                samples[(at - Before * stride)..],
                stride,
                stride,
                to,
                Stride,
                Width,
                Height,
                HevcInterPredictor.LumaTaps(down),
                bits - 8
            );
        else
        {
            HevcMotionSimd.Filter(
                samples[(at - Before * stride - Before)..],
                stride,
                1,
                _between,
                Stride,
                Width,
                Height + Taps - 1,
                HevcInterPredictor.LumaTaps(across),
                bits - 8
            );
            HevcMotionSimd.Filter(_between, Stride, to, Stride, Width, Height, HevcInterPredictor.LumaTaps(down));
        }
    }

    /// <summary>Tells what a vector costs that is expected near another, in 1/512 of a bit.</summary>
    internal int BitsOf(Vector vector, Vector near) => CostOf(vector.Y - near.Y, vector.X - near.X, false);

    protected override int CostOf(int down, int across, bool isFine) => costs.Of(across >> 1, down >> 1);
}
