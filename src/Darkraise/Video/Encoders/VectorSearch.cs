namespace Darkraise.Video.Encoders;

/// <summary>Finds from where in another picture a block comes.</summary>
internal abstract class VectorSearch
{
    internal const int Stride = 64;

    /// <summary>No vector leads further, in pixels, so that every difference of two can be written.</summary>
    internal const int Furthest = 1020;

    // How far a block may lie beyond the picture.
    private const int Beyond = 72;

    private readonly ushort[] _made = new ushort[64 * Stride + 64];
    private ushort[] _source = [];
    private int _sourceAt;
    private int _sourceStride;
    private PaddedPlane _plane = null!;
    private Vector _near;
    private bool _isFine;
    private double _price;

    protected int X { get; private set; }

    protected int Y { get; private set; }

    protected int Width { get; private set; }

    protected int Height { get; private set; }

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
        (X, Y, Width, Height, _price) = (x, y, width, height, price);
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
            for (int round = 0; round < Rounds; round++)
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

        Least = least;
        return vector;
    }

    /// <summary>What the vector costs that was found last, as <see cref="TryPart"/> tells it.</summary>
    internal double Least { get; private set; }

    private (int X, int Y) Clamp(int x, int y)
    {
        int left = Math.Max(-X - Beyond, -Furthest),
            right = Math.Min(_plane.Width + Beyond - X - Width, Furthest),
            top = Math.Max(-Y - Beyond, -FurthestDown),
            bottom = Math.Min(_plane.Height + Beyond - Y - Height, FurthestDown);
        return (Math.Clamp(x, left, Math.Max(left, right)), Math.Clamp(y, top, Math.Max(top, bottom)));
    }

    /// <summary>Tells of what size the pictures are, where that is asked before anything is sought.</summary>
    internal void LookIn(PaddedPlane plane) => _plane = plane;

    /// <summary>Whether a vector leads not too far.</summary>
    internal bool IsAllowed(Vector vector) =>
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
            _plane.Samples.AsSpan(_plane.PlaceOf(X + x, Y + y)),
            _plane.Stride,
            Width,
            Height
        );
        // Plain differences are larger than what is left of them in patterns.
        all += 2 * _price * cost;
        if (all < least)
            (least, best) = (all, (x, y));
    }

    /// <summary>Tells what a vector costs into the picture in which one was sought last.</summary>
    internal double TryPart(Vector vector)
    {
        double price = _price * CostOf(vector.Y - _near.Y, vector.X - _near.X, _isFine);
        if (((vector.X | vector.Y) & 7) == 0)
        {
            return price
                + SampleMatch.Patterns(
                    _source.AsSpan(_sourceAt),
                    _sourceStride,
                    _plane.Samples.AsSpan(_plane.PlaceOf(X + (vector.X >> 3), Y + (vector.Y >> 3))),
                    _plane.Stride,
                    Width,
                    Height
                );
        }

        Make(_plane, vector, 0, _made, false);
        return price + Compare(_made);
    }

    /// <summary>Tells how far what was made of the block is from what it is to be.</summary>
    internal double Compare(ushort[] made) =>
        SampleMatch.Patterns(_source.AsSpan(_sourceAt), _sourceStride, made, Stride, Width, Height);

    /// <summary>Makes the brightness of the block from another picture.</summary>
    /// <param name="plane">The picture.</param>
    /// <param name="vector">From where in it.</param>
    /// <param name="filter">How samples are mixed.</param>
    /// <param name="to">Where it goes, in rows of <see cref="Stride"/>.</param>
    /// <param name="isSecond">Whether it is mixed with what is there.</param>
    internal abstract void Make(PaddedPlane plane, Vector vector, int filter, ushort[] to, bool isSecond);

    /// <summary>How many pixels a vector leads up or down at most.</summary>
    internal int FurthestDown { get; init; } = Furthest;

    /// <summary>How often the square follows the best vector at most before it becomes smaller.</summary>
    internal int Rounds { get; init; } = 8;

    /// <summary>The largest sample.</summary>
    internal int MostSample { get; set; } = 255;

    /// <summary>Tells what a vector costs, in 1/512 of a bit, by how far it is from where it is expected.</summary>
    protected abstract int CostOf(int down, int across, bool isFine);
}
