namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// The frame AHD and PPG share: a band is cut into tiles that fit a core's cache, and every plane of a tile is dense, with
// each colour computed at every sample and taken where the pattern lacks it. Column 0 of a plane is Pad samples left of the
// tile and row 0 is Margin rows above it; samples outside the picture are 0. The rows and columns of a tile start at even
// positions, so every tile has the pattern's phase.
internal abstract unsafe class BayerWorker<TInt, TFloat> : BandWorker<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    protected const int Pad = 8;
    protected const int Margin = 5;
    protected const int TileWidth = 256;
    protected const int Stride = TileWidth + 2 * Pad;

    // A kernel reads a few samples past a row; past the last row they are still the plane's.
    private const int PlaneSize = Stride * (RawDemosaic.MaxBandRows + 2 * Margin) + 16;

    private readonly ushort* _row;
    private readonly int* _alternating;

    protected BayerWorker(BalancedMosaic source, int border, DemosaicScratch scratch)
        : base(source, border, scratch)
    {
        _row = scratch.Take<ushort>(Stride);
        _alternating = scratch.Take<int>(Stride + 1);
        for (int x = 0; x <= Stride; x++)
            _alternating[x] = x % 2 == 0 ? -1 : 0;
        Mosaic = scratch.Take<int>(PlaneSize);
        Red = scratch.Take<int>(PlaneSize);
        Green = scratch.Take<int>(PlaneSize);
        Blue = scratch.Take<int>(PlaneSize);
    }

    protected int* Mosaic { get; }

    // The finished planes of a tile.
    protected int* Red { get; }

    protected int* Green { get; }

    protected int* Blue { get; }

    protected static long TileBytes(BalancedMosaic source, int furtherPlanes) =>
        BandBytes(source)
        + DemosaicScratch.Bytes<ushort>(Stride)
        + DemosaicScratch.Bytes<int>(Stride + 1)
        + (4 + furtherPlanes) * DemosaicScratch.Bytes<int>(PlaneSize);

    protected static int* TakePlane(DemosaicScratch scratch) => scratch.Take<int>(PlaneSize);

    // All bits at every second sample of a plane's row: those of the colour, which the row must hold.
    protected int* Where(int color, int planeRow, int tileY) =>
        _alternating + (Source.Pattern.ColorAt(0, tileY - Margin + planeRow) == color ? 0 : 1);

    // The colour a plane's row holds beside green.
    protected int RowColor(int planeRow, int tileY)
    {
        int y = tileY - Margin + planeRow;
        int color = Source.Pattern.ColorAt(0, y);
        return color == 1 ? Source.Pattern.ColorAt(1, y) : color;
    }

    // Fills Red, Green and Blue for the rows from Margin on and the columns from Pad on.
    protected abstract void InterpolateTile(int tileX, int tileY, int planeRows);

    protected sealed override bool Interpolate(int first, int end, ushort* rgb, BandRunner runner)
    {
        int planeRows = end - first + 2 * Margin;
        for (int tileX = 0; tileX < Source.Width; tileX += TileWidth)
        {
            if (!runner.Continue())
                return false;

            for (int r = 0; r < planeRows; r++)
            {
                Source.ReadRow<TInt, TFloat>(first - Margin + r, tileX - Pad, Stride, _row);
                for (int x = 0; x < Stride; x += TInt.Count)
                    TInt.Store(TInt.Load(_row + x), Mosaic + r * Stride + x);
            }

            InterpolateTile(tileX, first, planeRows);
            int columns = Math.Min(TileWidth, Source.Width - tileX);
            for (int r = Margin; r < planeRows - Margin; r++)
            {
                int at = r * Stride + Pad;
                ushort* target = rgb + ((long)(r - Margin) * Source.Width + tileX) * 3;
                for (int x = 0; x < columns; x++, target += 3)
                {
                    target[0] = (ushort)Red[at + x];
                    target[1] = (ushort)Green[at + x];
                    target[2] = (ushort)Blue[at + x];
                }
            }
        }

        return true;
    }

    protected static TInt Clip(TInt value) => TInt.Max(TInt.Splat(0), TInt.Min(value, TInt.Splat(65535)));

    // The value, no lower than the smaller and no higher than the larger of the two others.
    protected static TInt Between(TInt value, TInt a, TInt b) => TInt.Max(TInt.Min(a, b), TInt.Min(value, TInt.Max(a, b)));
}
