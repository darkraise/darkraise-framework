// Origin: https://dechifro.org/dcraw/dcraw.c (lin_interpolate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Each missing colour is the mean of its samples among the eight neighbours, those beside, above and below counting twice.
// Any pattern will do: where one has no such colour among the neighbours, the border rule searches further out. The weights
// are divided out exactly. dcraw multiplies by 256 over their sum, the fraction dropped, which is the same for Bayer patterns
// and up to 2.4 percent too dark for others.
internal sealed unsafe class BilinearWorker<TInt, TFloat> : BandWorker<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    private const int Border = 1;
    private const int Pad = 8;
    private const int MostSide = 8;

    // A pattern's row, one entry before it and a vector's more after it.
    private const int PatternLength = 1 + MostSide + 1 + 8;

    private readonly int _stride;
    private readonly ushort* _rows;
    private readonly int* _values;

    // For each row of the pattern and each colour: all bits where the pattern has it, and 1 over the neighbours' weights, 0
    // where no neighbour has it.
    private readonly int* _present;
    private readonly float* _factors;
    private readonly bool _hasGaps;

    private BilinearWorker(BalancedMosaic source, DemosaicScratch scratch)
        : base(source, Border, scratch)
    {
        _stride = Length(source);
        _rows = scratch.Take<ushort>(3L * _stride);
        _values = scratch.Take<int>(3L * _stride);
        _present = scratch.Take<int>(MostSide * 3 * PatternLength);
        _factors = scratch.Take<float>(MostSide * 3 * PatternLength);
        RawMosaic pattern = source.Pattern;
        for (int y = 0; y < pattern.Rows; y++)
        {
            for (int color = 0; color < 3; color++)
            {
                int at = Entry(y, color, 0);
                for (int x = -1; x < PatternLength - 1; x++)
                {
                    int weight = Weight(pattern, x, y, color);
                    _present[at + x] = pattern.ColorAt(x, y) == color ? -1 : 0;
                    _factors[at + x] = weight == 0 ? 0 : 1f / weight;
                    _hasGaps |= weight == 0 && pattern.ColorAt(x, y) != color;
                }
            }
        }
    }

    public static DemosaicPlan Plan(BalancedMosaic source) =>
        new(
            Bands(source),
            int.MaxValue,
            BandBytes(source)
                + DemosaicScratch.Bytes<ushort>(3L * Length(source))
                + DemosaicScratch.Bytes<int>(3L * Length(source))
                + DemosaicScratch.Bytes<int>(MostSide * 3 * PatternLength)
                + DemosaicScratch.Bytes<float>(MostSide * 3 * PatternLength),
            scratch => new BilinearWorker<TInt, TFloat>(source, scratch)
        );

    protected override bool Interpolate(int first, int end, ushort* rgb, BandRunner runner)
    {
        int width = Source.Width;
        int inner = Math.Max(first, 1);
        int innerEnd = Math.Min(end, Source.Height - 1);
        for (int y = inner - 1; y < Math.Min(inner + 1, Source.Height); y++)
            ReadRow(y);
        for (int y = inner; y < innerEnd; y++)
        {
            if (!runner.Continue())
                return false;

            ReadRow(y + 1);
            for (int color = 0; color < 3; color++)
                ColorRow(y, color);

            ushort* target = rgb + (long)(y - first) * width * 3;
            int* red = _values;
            int* green = red + _stride;
            int* blue = green + _stride;
            for (int x = 0; x < width; x++, target += 3)
            {
                target[0] = (ushort)red[x];
                target[1] = (ushort)green[x];
                target[2] = (ushort)blue[x];
            }

            if (_hasGaps)
                FillGaps(y, rgb + (long)(y - first) * width * 3);
        }

        return true;
    }

    private void FillGaps(int y, ushort* row)
    {
        RawMosaic pattern = Source.Pattern;
        for (int color = 0; color < 3; color++)
        {
            for (int phase = 0; phase < pattern.Columns; phase++)
            {
                int at = Entry(y % pattern.Rows, color, phase);
                if (_present[at] != 0 || _factors[at] != 0)
                    continue;

                for (int x = phase; x < Source.Width; x += pattern.Columns)
                    row[x * 3 + color] = (ushort)BorderRule.Mean(Source, y, x, color);
            }
        }
    }

    private static int Length(BalancedMosaic source) => source.Width + 2 * Pad;

    private static int Entry(int y, int color, int x) => (y * 3 + color) * PatternLength + 1 + x;

    // The weights of a colour among a sample's neighbours.
    private static int Weight(RawMosaic pattern, int x, int y, int color)
    {
        int weight = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx, dy) != (0, 0) && pattern.ColorAt(x + dx, y + dy) == color)
                    weight += dx == 0 || dy == 0 ? 2 : 1;
            }
        }

        return weight;
    }

    private ushort* RowAt(int y) => _rows + (long)(y % 3) * _stride + Pad;

    private void ReadRow(int y) => Source.ReadRow<TInt, TFloat>(y, -Pad, _stride, RowAt(y) - Pad);

    private void ColorRow(int y, int color)
    {
        int rows = Source.Pattern.Rows;
        int columns = Source.Pattern.Columns;
        ushort* above = RowAt(y - 1);
        ushort* row = RowAt(y);
        ushort* below = RowAt(y + 1);
        int* inAbove = _present + Entry((y - 1) % rows, color, 0);
        int* inRow = _present + Entry(y % rows, color, 0);
        int* inBelow = _present + Entry((y + 1) % rows, color, 0);
        float* factors = _factors + Entry(y % rows, color, 0);
        int* target = _values + (long)color * _stride;
        TFloat half = TFloat.Splat(0.5f);
        int phase = 0;
        for (int x = 0; x < Source.Width; x += TInt.Count)
        {
            TInt corners =
                At(above + x, inAbove + phase, -1)
                + At(above + x, inAbove + phase, 1)
                + At(below + x, inBelow + phase, -1)
                + At(below + x, inBelow + phase, 1);
            TInt sides =
                At(above + x, inAbove + phase, 0)
                + At(below + x, inBelow + phase, 0)
                + At(row + x, inRow + phase, -1)
                + At(row + x, inRow + phase, 1);

            // The sum is under 2^20 and the weights at most 12, so the half keeps the rounding of floats out of the quotient.
            TFloat sum = TInt.ToFloat(corners + (sides << 1));
            TInt value = TFloat.Truncate((sum + half) * TFloat.Load(factors + phase));
            TInt.Store(TInt.Select(TInt.Load(inRow + phase), TInt.Load(row + x), value), target + x);
            phase = (phase + TInt.Count) % columns;
        }
    }

    private static TInt At(ushort* row, int* present, int step) => TInt.Load(row + step) & TInt.Load(present + step);
}
