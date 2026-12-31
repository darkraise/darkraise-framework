// Origin: https://dechifro.org/dcraw/dcraw.c (ahd_interpolate, cielab)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Adaptive Homogeneity-Directed interpolation, after Keigo Hirakawa, Thomas Parks and Paul Lee: the picture is interpolated
// once along the rows and once along the columns, and each sample is taken from the direction in which the colours around it
// change least.
internal sealed unsafe class AhdWorker<TInt, TFloat> : BayerWorker<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    private const int Border = 5;

    // The homogeneity of samples nearer than this to an edge is not measured.
    private const int Unmeasured = 4;

    private readonly CameraLab _lab;

    // The picture along the columns; the one along the rows uses the finished planes, which the choice overwrites.
    private readonly int* _red;
    private readonly int* _green;
    private readonly int* _blue;
    private readonly LabPlanes _rowsLab;
    private readonly LabPlanes _columnsLab;

    // How many more neighbours the columns' picture is like than the rows' picture is.
    private readonly int* _lead;
    private readonly int* _sums;
    private readonly int* _measured;

    private AhdWorker(BalancedMosaic source, CameraLab lab, DemosaicScratch scratch)
        : base(source, Border, scratch)
    {
        _lab = lab;
        _red = TakePlane(scratch);
        _green = TakePlane(scratch);
        _blue = TakePlane(scratch);
        _rowsLab = new LabPlanes(TakePlane(scratch), TakePlane(scratch), TakePlane(scratch));
        _columnsLab = new LabPlanes(TakePlane(scratch), TakePlane(scratch), TakePlane(scratch));
        _lead = TakePlane(scratch);
        _sums = scratch.Take<int>(Stride + 16);
        _measured = scratch.Take<int>(Stride);
    }

    public static DemosaicPlan Plan(BalancedMosaic source, CameraLab lab) =>
        new(
            Bands(source),
            int.MaxValue,
            TileBytes(source, 10) + DemosaicScratch.Bytes<int>(Stride + 16) + DemosaicScratch.Bytes<int>(Stride),
            scratch => new AhdWorker<TInt, TFloat>(source, lab, scratch)
        );

    protected override void InterpolateTile(int tileX, int tileY, int planeRows)
    {
        for (int x = 0; x < Stride; x++)
            _measured[x] = tileX - Pad + x >= Unmeasured && tileX - Pad + x < Source.Width - Unmeasured ? -1 : 0;

        for (int r = 2; r < planeRows - 2; r++)
            GreenRow(r, Where(1, r, tileY));
        fixed (
            float* roots = CameraLab.Roots,
                matrix = _lab.Matrix
        )
        {
            for (int r = 3; r < planeRows - 3; r++)
            {
                int* green = Where(1, r, tileY);
                bool red = RowColor(r, tileY) == 0;
                OtherColors(r, green, Green, red ? Red : Blue, red ? Blue : Red);
                LabRow(r, Red, Green, Blue, _rowsLab, roots, matrix);
                OtherColors(r, green, _green, red ? _red : _blue, red ? _blue : _red);
                LabRow(r, _red, _green, _blue, _columnsLab, roots, matrix);
            }
        }

        for (int r = 4; r < planeRows - 4; r++)
        {
            int y = tileY - Margin + r;
            if (y >= Unmeasured && y < Source.Height - Unmeasured)
                LeadRow(r);
            else
                new Span<int>(_lead + r * Stride, Stride).Clear();
        }

        for (int r = Margin; r < planeRows - Margin; r++)
            ChooseRow(r);
    }

    private void GreenRow(int r, int* green)
    {
        int* mosaic = Mosaic + r * Stride;
        int* rows = Green + r * Stride;
        int* columns = _green + r * Stride;
        for (int x = 0; x < Stride; x += TInt.Count)
        {
            int* at = mosaic + x;
            TInt own = TInt.Load(at);
            TInt isGreen = TInt.Load(green + x);
            TInt.Store(TInt.Select(isGreen, own, GreenBetween(at, own, 1)), rows + x);
            TInt.Store(TInt.Select(isGreen, own, GreenBetween(at, own, Stride)), columns + x);
        }
    }

    private static TInt GreenBetween(int* at, TInt own, int step)
    {
        TInt before = TInt.Load(at - step);
        TInt after = TInt.Load(at + step);
        TInt value = (((before + own + after) << 1) - TInt.Load(at - 2 * step) - TInt.Load(at + 2 * step)) >> 2;
        return Between(value, before, after);
    }

    // beside is the plane of the colour the row holds beside green, across the plane of the one it lacks.
    private void OtherColors(int r, int* green, int* greenPlane, int* beside, int* across)
    {
        int* mosaic = Mosaic + r * Stride;
        greenPlane += r * Stride;
        beside += r * Stride;
        across += r * Stride;
        TInt one = TInt.Splat(1);
        for (int x = 0; x < Stride; x += TInt.Count)
        {
            int* m = mosaic + x;
            int* g = greenPlane + x;
            TInt own = TInt.Load(m);
            TInt isGreen = TInt.Load(green + x);
            TInt horizontal = own + ((TInt.Load(m - 1) + TInt.Load(m + 1) - TInt.Load(g - 1) - TInt.Load(g + 1)) >> 1);
            TInt vertical =
                own + ((TInt.Load(m - Stride) + TInt.Load(m + Stride) - TInt.Load(g - Stride) - TInt.Load(g + Stride)) >> 1);
            TInt corners =
                TInt.Load(m - Stride - 1) + TInt.Load(m - Stride + 1) + TInt.Load(m + Stride - 1) + TInt.Load(m + Stride + 1);
            TInt greens =
                TInt.Load(g - Stride - 1) + TInt.Load(g - Stride + 1) + TInt.Load(g + Stride - 1) + TInt.Load(g + Stride + 1);
            TInt diagonal = TInt.Load(g) + ((corners - greens + one) >> 2);
            TInt.Store(TInt.Select(isGreen, Clip(horizontal), own), beside + x);
            TInt.Store(Clip(TInt.Select(isGreen, vertical, diagonal)), across + x);
        }
    }

    private static void LabRow(int r, int* red, int* green, int* blue, LabPlanes lab, float* roots, float* matrix)
    {
        int at = r * Stride;
        for (int x = at; x < at + Stride; x += TInt.Count)
        {
            TFloat redValue = TInt.ToFloat(TInt.Load(red + x));
            TFloat greenValue = TInt.ToFloat(TInt.Load(green + x));
            TFloat blueValue = TInt.ToFloat(TInt.Load(blue + x));
            LabLanes<TInt, TFloat>.Convert(redValue, greenValue, blueValue, roots, matrix, out TInt l, out TInt a, out TInt b);
            TInt.Store(l, lab.L + x);
            TInt.Store(a, lab.A + x);
            TInt.Store(b, lab.B + x);
        }
    }

    private void LeadRow(int r)
    {
        LabPlanes rows = _rowsLab;
        LabPlanes columns = _columnsLab;
        int* target = _lead + r * Stride;
        for (int x = 0; x < Stride; x += TInt.Count)
        {
            int at = r * Stride + x;
            Differ(rows, at, -1, out TInt l0, out TInt c0);
            Differ(rows, at, 1, out TInt l1, out TInt c1);
            Differ(columns, at, -Stride, out TInt l2, out TInt c2);
            Differ(columns, at, Stride, out TInt l3, out TInt c3);
            TInt mostL = TInt.Min(TInt.Max(l0, l1), TInt.Max(l2, l3));
            TInt mostC = TInt.Min(TInt.Max(c0, c1), TInt.Max(c2, c3));
            TInt lead = Alike(l0, c0, mostL, mostC) + Alike(l1, c1, mostL, mostC);
            lead -= Alike(l2, c2, mostL, mostC) + Alike(l3, c3, mostL, mostC);
            Differ(rows, at, -Stride, out l0, out c0);
            Differ(rows, at, Stride, out l1, out c1);
            Differ(columns, at, -1, out l2, out c2);
            Differ(columns, at, 1, out l3, out c3);
            lead += Alike(l0, c0, mostL, mostC) + Alike(l1, c1, mostL, mostC);
            lead -= Alike(l2, c2, mostL, mostC) + Alike(l3, c3, mostL, mostC);
            TInt.Store(lead & TInt.Load(_measured + x), target + x);
        }
    }

    // The squares of a and b wrap as unsigned numbers; taken from the lowest int, they compare as such.
    private static void Differ(LabPlanes lab, int at, int step, out TInt lightness, out TInt color)
    {
        lightness = TInt.Abs(TInt.Load(lab.L + at) - TInt.Load(lab.L + at + step));
        TInt a = TInt.Load(lab.A + at) - TInt.Load(lab.A + at + step);
        TInt b = TInt.Load(lab.B + at) - TInt.Load(lab.B + at + step);
        color = a * a + b * b + TInt.Splat(int.MinValue);
    }

    // -1 where a neighbour is within both distances.
    private static TInt Alike(TInt lightness, TInt color, TInt mostL, TInt mostC) =>
        TInt.LessOrEqual(lightness, mostL) & TInt.LessOrEqual(color, mostC);

    private void ChooseRow(int r)
    {
        int at = r * Stride;
        for (int x = 0; x < Stride; x += TInt.Count)
        {
            int* lead = _lead + at + x;
            TInt.Store(TInt.Load(lead - Stride) + TInt.Load(lead) + TInt.Load(lead + Stride), _sums + x);
        }

        TInt zero = TInt.Splat(0);
        for (int x = Pad; x < Pad + TileWidth; x += TInt.Count)
        {
            TInt sum = TInt.Load(_sums + x - 1) + TInt.Load(_sums + x) + TInt.Load(_sums + x + 1);
            TInt useColumns = TInt.Less(zero, sum);
            TInt useRows = TInt.Less(sum, zero);
            Choose(Red + at + x, _red + at + x, useRows, useColumns);
            Choose(Green + at + x, _green + at + x, useRows, useColumns);
            Choose(Blue + at + x, _blue + at + x, useRows, useColumns);
        }
    }

    private static void Choose(int* rows, int* columns, TInt useRows, TInt useColumns)
    {
        TInt alongRows = TInt.Load(rows);
        TInt alongColumns = TInt.Load(columns);
        TInt mean = (alongRows + alongColumns) >> 1;
        TInt.Store(TInt.Select(useRows, alongRows, TInt.Select(useColumns, alongColumns, mean)), rows);
    }

    private readonly struct LabPlanes(int* l, int* a, int* b)
    {
        public readonly int* L = l;
        public readonly int* A = a;
        public readonly int* B = b;
    }
}
