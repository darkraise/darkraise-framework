// Origin: https://dechifro.org/dcraw/dcraw.c (ppg_interpolate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Patterned Pixel Grouping, after Alain Desbiolles: green comes from the direction of the smaller gradient, red and blue
// from their differences to green.
internal sealed unsafe class PpgWorker<TInt, TFloat> : BayerWorker<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    private const int Border = 1;

    // Green has a wider window than red and blue: nearer to an edge than this it is the mean of its neighbours.
    private const int GreenBorder = 3;

    private PpgWorker(BalancedMosaic source, DemosaicScratch scratch)
        : base(source, Border, scratch) { }

    public static DemosaicPlan Plan(BalancedMosaic source) =>
        new(Bands(source), int.MaxValue, TileBytes(source, 0), scratch => new PpgWorker<TInt, TFloat>(source, scratch));

    protected override void InterpolateTile(int tileX, int tileY, int planeRows)
    {
        for (int r = Margin - 1; r < planeRows - Margin + 1; r++)
        {
            GreenRow(r, Where(1, r, tileY));
            GreenEdges(r, tileX, tileY);
        }

        for (int r = Margin; r < planeRows - Margin; r++)
        {
            bool red = RowColor(r, tileY) == 0;
            OtherColors(r, Where(1, r, tileY), red ? Red : Blue, red ? Blue : Red);
        }
    }

    private void GreenRow(int r, int* green)
    {
        int* mosaic = Mosaic + r * Stride;
        int* target = Green + r * Stride;
        for (int x = 0; x < Stride; x += TInt.Count)
        {
            int* at = mosaic + x;
            TInt own = TInt.Load(at);
            Guess(at, own, 1, out TInt horizontal, out TInt rowGradient);
            Guess(at, own, Stride, out TInt vertical, out TInt columnGradient);
            TInt value = TInt.Select(TInt.Less(columnGradient, rowGradient), vertical, horizontal);
            TInt.Store(TInt.Select(TInt.Load(green + x), own, value), target + x);
        }
    }

    private static void Guess(int* at, TInt own, int step, out TInt value, out TInt gradient)
    {
        TInt before = TInt.Load(at - step);
        TInt after = TInt.Load(at + step);
        TInt farBefore = TInt.Load(at - 2 * step);
        TInt farAfter = TInt.Load(at + 2 * step);
        TInt near = TInt.Abs(farBefore - own) + TInt.Abs(farAfter - own) + TInt.Abs(before - after);
        TInt far = TInt.Abs(TInt.Load(at + 3 * step) - after) + TInt.Abs(TInt.Load(at - 3 * step) - before);
        gradient = near + (near << 1) + (far << 1);
        value = Between((((before + own + after) << 1) - farBefore - farAfter) >> 2, before, after);
    }

    private void GreenEdges(int r, int tileX, int tileY)
    {
        int y = tileY - Margin + r;
        if (y < 0 || y >= Source.Height)
            return;

        int from = Math.Max(0, tileX - 1);
        int to = Math.Min(Source.Width, tileX + TileWidth + 1);
        bool whole = y < GreenBorder || y >= Source.Height - GreenBorder;
        int* row = Green + r * Stride + Pad - tileX;
        for (int x = from; x < to; x++)
        {
            if (!whole && x >= GreenBorder && x < Source.Width - GreenBorder)
                x = Math.Min(to, Source.Width - GreenBorder);
            if (x < to && Source.Pattern.ColorAt(x, y) != 1)
                row[x] = BorderRule.Green(Source, y, x);
        }
    }

    // beside is the plane of the colour the row holds beside green, across the plane of the one it lacks.
    private void OtherColors(int r, int* green, int* beside, int* across)
    {
        int* mosaic = Mosaic + r * Stride;
        int* greenPlane = Green + r * Stride;
        beside += r * Stride;
        across += r * Stride;
        for (int x = Pad; x < Pad + TileWidth; x += TInt.Count)
        {
            int* m = mosaic + x;
            int* g = greenPlane + x;
            TInt own = TInt.Load(m);
            TInt twice = TInt.Load(g) << 1;
            TInt isGreen = TInt.Load(green + x);
            TInt horizontal = Sum(m, g, twice, 1) >> 1;
            TInt vertical = Sum(m, g, twice, Stride) >> 1;

            TInt falling = Sum(m, g, twice, Stride + 1);
            TInt rising = Sum(m, g, twice, Stride - 1);
            TInt fallingGradient = Gradient(m, g, Stride + 1);
            TInt risingGradient = Gradient(m, g, Stride - 1);
            TInt diagonal = TInt.Select(
                TInt.Less(risingGradient, fallingGradient),
                rising >> 1,
                TInt.Select(TInt.Less(fallingGradient, risingGradient), falling >> 1, (falling + rising) >> 2)
            );

            TInt.Store(TInt.Select(isGreen, Clip(horizontal), own), beside + x);
            TInt.Store(Clip(TInt.Select(isGreen, vertical, diagonal)), across + x);
        }
    }

    private static TInt Sum(int* mosaic, int* green, TInt twice, int step) =>
        TInt.Load(mosaic - step) + TInt.Load(mosaic + step) + twice - TInt.Load(green - step) - TInt.Load(green + step);

    private static TInt Gradient(int* mosaic, int* green, int step)
    {
        TInt middle = TInt.Load(green);
        return TInt.Abs(TInt.Load(mosaic - step) - TInt.Load(mosaic + step))
            + TInt.Abs(TInt.Load(green - step) - middle)
            + TInt.Abs(TInt.Load(green + step) - middle);
    }
}
