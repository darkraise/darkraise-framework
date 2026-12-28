using Darkraise.Video.Vp9;

namespace Darkraise.Video.Encoders;

/// <summary>Finds from where in another picture a block comes.</summary>
internal abstract class VectorSearch
{
    internal const int Stride = 64;

    private const int Taps = 8,
        // No vector leads further, in pixels, so that every difference of two can be written.
        Furthest = 1020,
        // How far a block may lie beyond the picture.
        Beyond = 72;

    private readonly ushort[] _made = new ushort[64 * Stride + 64];
    private readonly ushort[] _between = new ushort[(64 + Taps) * Stride + 64];
    private ushort[] _source = [];
    private int _sourceAt;
    private int _sourceStride;
    private PaddedPlane _plane = null!;
    private Vector _near;
    private bool _isFine;
    private double _price;
    private int _x;
    private int _y;
    private int _width;
    private int _height;

    /// <summary>Begins with a block.</summary>
    /// <param name="source">The brightness it is to have.</param>
    /// <param name="stride">How many samples lie between two rows of it.</param>
    /// <param name="x">Where the block is.</param>
    /// <param name="y">In which row it begins.</param>
    /// <param name="width">How wide it is.</param>
    /// <param name="height">How high it is.</param>
    /// <param name="price">What 1/512 of a bit is worth, as <see cref="SampleMatch.Patterns"/> tells differences.</param>
    internal void Begin(ushort[] source, int stride, int x, int y, int width, int height, double price)
    {
        (_source, _sourceStride, _sourceAt) = (source, stride, y * stride + x);
        (_x, _y, _width, _height, _price) = (x, y, width, height, price);
    }

    /// <summary>Finds the best vector near others.</summary>
    /// <param name="plane">The other picture.</param>
    /// <param name="near">The vector from which the difference is written.</param>
    /// <param name="isFine">Whether it can have eighths of a pixel.</param>
    /// <param name="starts">Where to begin.</param>
    /// <param name="reach">How far to look around the best of them first, in pixels.</param>
    internal Vector Find(PaddedPlane plane, Vector near, bool isFine, ReadOnlySpan<Vector> starts, int reach)
    {
        (_plane, _near, _isFine) = (plane, near, isFine);
        (int x, int y) best = (0, 0);
        double least = double.MaxValue;
        Span<(int X, int Y)> seen = stackalloc (int X, int Y)[starts.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            (int x, int y) start = Clamp(starts[i].X + 4 >> 3, starts[i].Y + 4 >> 3);
            seen[i] = start;
            if (!seen[..i].Contains(start))
                TryWhole(start.x, start.y, ref best, ref least);
        }

        // A square around the best, which follows it, and then becomes smaller.
        for (int step = reach; step > 0; step >>= 1)
        {
            for (int round = 0; round < 8; round++)
            {
                (int x, int y) middle = best;
                for (int i = 0; i < 9; i++)
                {
                    if (i != 4)
                        TryWhole(middle.x + (i % 3 - 1) * step, middle.y + (i / 3 - 1) * step, ref best, ref least);
                }

                if (best == middle)
                    break;
            }
        }

        var vector = new Vector((short)(best.x * 8), (short)(best.y * 8));
        return Refine(vector);
    }

    // Goes to halves, quarters and eighths of a pixel: along both axes, and then to where the better ones of both meet.
    private Vector Refine(Vector vector)
    {
        double least = TryPart(vector);
        for (int step = 4; step > (_isFine ? 0 : 1); step >>= 1)
        {
            Vector middle = vector;
            double left = Try(-step, 0),
                right = Try(step, 0),
                above = Try(0, -step),
                below = Try(0, step);
            Try(left < right ? -step : step, above < below ? -step : step);

            double Try(int x, int y)
            {
                var own = new Vector((short)(middle.X + x), (short)(middle.Y + y));
                if (!IsAllowed(own))
                    return double.MaxValue;
                double cost = TryPart(own);
                if (cost < least)
                    (least, vector) = (cost, own);
                return cost;
            }
        }

        return vector;
    }

    private (int X, int Y) Clamp(int x, int y)
    {
        int left = Math.Max(-_x - Beyond, -Furthest),
            right = Math.Min(_plane.Width + Beyond - _x - _width, Furthest),
            top = Math.Max(-_y - Beyond, -Furthest),
            bottom = Math.Min(_plane.Height + Beyond - _y - _height, Furthest);
        return (Math.Clamp(x, left, Math.Max(left, right)), Math.Clamp(y, top, Math.Max(top, bottom)));
    }

    private bool IsAllowed(Vector vector) =>
        Clamp(vector.X >> 3, vector.Y >> 3) == (vector.X >> 3, vector.Y >> 3)
        && Clamp(vector.X + 7 >> 3, vector.Y + 7 >> 3) == (vector.X + 7 >> 3, vector.Y + 7 >> 3);

    private void TryWhole(int x, int y, ref (int X, int Y) best, ref double least)
    {
        if (Clamp(x, y) != (x, y))
            return;
        int cost = CostOf(y * 8 - _near.Y, x * 8 - _near.X, _isFine);
        double all = SampleMatch.Differences(
            _source.AsSpan(_sourceAt),
            _sourceStride,
            _plane.Samples.AsSpan(_plane.PlaceOf(_x + x, _y + y)),
            _plane.Stride,
            _width,
            _height
        );
        // Plain differences are larger than what is left of them in patterns.
        all += 2 * _price * cost;
        if (all < least)
            (least, best) = (all, (x, y));
    }

    private double TryPart(Vector vector)
    {
        Make(_plane, vector, 0, _made, false);
        return _price * CostOf(vector.Y - _near.Y, vector.X - _near.X, _isFine) + Compare(_made);
    }

    /// <summary>Tells how far what was made of the block is from what it is to be.</summary>
    internal double Compare(ushort[] made) =>
        SampleMatch.Patterns(_source.AsSpan(_sourceAt), _sourceStride, made, Stride, _width, _height);

    /// <summary>Makes the brightness of the block from another picture.</summary>
    /// <param name="plane">The picture.</param>
    /// <param name="vector">From where in it.</param>
    /// <param name="filter">How samples are mixed.</param>
    /// <param name="to">Where it goes, in rows of <see cref="Stride"/>.</param>
    /// <param name="isSecond">Whether it is mixed with what is there.</param>
    internal void Make(PaddedPlane plane, Vector vector, int filter, ushort[] to, bool isSecond)
    {
        int at = plane.PlaceOf(_x + (vector.X >> 3), _y + (vector.Y >> 3)),
            across = 2 * (vector.X & 7),
            down = 2 * (vector.Y & 7);
        ReadOnlySpan<short> first = KernelsOf(filter, _width).Slice(across * Taps, Taps),
            second = KernelsOf(filter, _height).Slice(down * Taps, Taps);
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
                _width,
                _height + 7,
                first,
                false,
                MostSample
            );
            Vp9Motion.Filter(_between, 3 * Stride, Stride, Stride, to, 0, Stride, _width, _height, second, isSecond, MostSample);
            return;
        }

        if (across == 0 && down == 0)
        {
            Vp9Motion.Copy(from[at..], plane.Stride, to, Stride, _width, _height, isSecond);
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
            _width,
            _height,
            across != 0 ? first : second,
            isSecond,
            MostSample
        );
    }

    /// <summary>The largest sample.</summary>
    internal int MostSample { get; set; } = 255;

    /// <summary>Tells what a vector costs, in 1/512 of a bit, by how far it is from where it is expected.</summary>
    protected abstract int CostOf(int down, int across, bool isFine);

    /// <summary>Gives the 16 kernels of 8 that mix samples along a side of a block.</summary>
    protected abstract ReadOnlySpan<short> KernelsOf(int filter, int side);
}
