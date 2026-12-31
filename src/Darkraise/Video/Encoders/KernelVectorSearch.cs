using Darkraise.Video.Vp9;

namespace Darkraise.Video.Encoders;

/// <summary>Finds vectors where samples between others are mixed from eight, across and then down.</summary>
internal abstract class KernelVectorSearch : VectorSearch
{
    private const int Taps = 8;

    private readonly ushort[] _between = new ushort[(64 + Taps) * Stride + 64];

    /// <inheritdoc/>
    internal override void Make(PaddedPlane plane, Vector vector, int filter, ushort[] to, bool isSecond)
    {
        int at = plane.PlaceOf(X + (vector.X >> 3), Y + (vector.Y >> 3)),
            across = 2 * (vector.X & 7),
            down = 2 * (vector.Y & 7);
        ReadOnlySpan<short> first = KernelsOf(filter, Width).Slice(across * Taps, Taps),
            second = KernelsOf(filter, Height).Slice(down * Taps, Taps);
        ReadOnlySpan<ushort> from = plane.Samples;
        if (across != 0 && down != 0)
        {
            Vp9Motion.Filter(
                from,
                at - 3 * plane.Stride,
                plane.Stride,
                1,
                _between,
                0,
                Stride,
                Width,
                Height + 7,
                first,
                false,
                MostSample
            );
            Vp9Motion.Filter(_between, 3 * Stride, Stride, Stride, to, 0, Stride, Width, Height, second, isSecond, MostSample);
            return;
        }

        if (across == 0 && down == 0)
        {
            Vp9Motion.Copy(from[at..], plane.Stride, to, Stride, Width, Height, isSecond);
            return;
        }

        int step = across != 0 ? 1 : plane.Stride;
        Vp9Motion.Filter(
            from,
            at,
            plane.Stride,
            step,
            to,
            0,
            Stride,
            Width,
            Height,
            across != 0 ? first : second,
            isSecond,
            MostSample
        );
    }

    /// <summary>Gives the 16 kernels of 8 that mix samples along a side of a block.</summary>
    protected abstract ReadOnlySpan<short> KernelsOf(int filter, int side);
}
