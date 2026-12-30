// Origin: https://dechifro.org/dcraw/dcraw.c (xtrans_interpolate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// What the workers of one X-Trans run share: where the tiles lie, how far each row of tiles is, and its last rows. A tile
// covers 16 rows and columns of its neighbours and reads there what the ones above, right above and left of it have
// written, as in the origin, where they write into the picture they read; so it starts when those are done, and the result
// does not depend on the number of workers.
internal sealed class XTransFrame
{
    public const int TileSide = 512;

    // How far apart tiles start; the first starts Start samples from the picture's corner.
    public const int TileStep = TileSide - 16;
    public const int Start = 3;

    // A tile's result starts so far inside it.
    public const int Inset = 8;

    // A picture with a side no longer than this has no tile.
    public const int NoRoom = 22;

    public XTransFrame(BalancedMosaic source, XTransLayout layout, CameraLab lab, int passes)
    {
        Source = source;
        Layout = layout;
        Lab = lab;
        Passes = passes;
        TileRows = Tiles(source.Height);
        TileColumns = Tiles(source.Width);
        Done = new int[TileRows];
        Seams = new nint[TileRows];
    }

    public BalancedMosaic Source { get; }

    public XTransLayout Layout { get; }

    public CameraLab Lab { get; }

    public int Passes { get; }

    public int TileRows { get; }

    public int TileColumns { get; }

    // How many tiles of each row are done.
    public int[] Done { get; }

    // The rows of each row of tiles that the next one reads, in the memory of its worker.
    public nint[] Seams { get; }

    // The first row of the picture a row of tiles gives; the first and the last take the border along.
    public int FirstRow(int tileRow) =>
        tileRow == 0 ? 0
        : tileRow == TileRows ? Source.Height
        : Start + tileRow * TileStep + Inset;

    private static int Tiles(int length) => (length - NoRoom + TileStep - 1) / TileStep;
}

// Frank Markesteijn's interpolation for X-Trans sensors, in one pass over four directions or in three over eight. The work
// is done plane by plane, a vector of samples at a time: each step computes its value at every sample and stores it at the
// places it is meant for. As LibRaw 0.22.1 and unlike dcraw, one pass fills the green blocks in all four directions, not
// in two, and the squares it compares are floats, where dcraw's ints overflow.
internal sealed unsafe class XTransWorker<TInt, TFloat> : DemosaicWorker
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    private const int Side = XTransFrame.TileSide;
    private const int Border = 8;
    private const int SeamRows = 8;
    private const int MostRows = Side + 6;

    // Beside the samples of a row there is room for one vector, and before a mosaic row for the window of the first ones.
    private const int Stride = Side + 8;
    private const int MosaicPad = 8;
    private const int MosaicStride = Side + 2 * MosaicPad;
    private const int MosaicMargin = 3;
    private const int MaskLength = Stride + 8;

    // Planes a multiple of 4096 bytes apart would share the same few lines of the first cache.
    private const int PlaneSize = Side * Stride + 13 * 32;
    private const int LabRows = 3;
    private const int ChangeRows = 3;
    private const int AlikeRows = 5;

    // How near to a tile's edge each step comes.
    private static readonly int[] s_margins = [0, 2, 3];

    private readonly XTransFrame _frame;
    private readonly BalancedMosaic _source;
    private readonly XTransLayout _layout;
    private readonly int _directions;
    private readonly ushort* _rgb;
    private readonly ushort*[] _seams = new ushort*[2];
    private readonly ushort* _mosaic;
    private readonly ushort* _least;
    private readonly ushort* _most;
    private readonly ushort* _planes;
    private readonly int* _lab;
    private readonly float* _changes;
    private readonly int* _alike;
    private readonly int* _values;
    private readonly int* _masks;
    private readonly int* _colors;
    private int _seam;

    private XTransWorker(XTransFrame frame, DemosaicScratch scratch)
    {
        _frame = frame;
        _source = frame.Source;
        _layout = frame.Layout;
        _directions = Directions(frame);
        _rgb = scratch.Take<ushort>(RowsLength(frame));
        _seams[0] = scratch.Take<ushort>(SeamLength(frame));
        _seams[1] = scratch.Take<ushort>(SeamLength(frame));
        _mosaic = scratch.Take<ushort>(MosaicLength);
        _least = scratch.Take<ushort>(PlaneSize);
        _most = scratch.Take<ushort>(PlaneSize);
        _planes = scratch.Take<ushort>(_directions * 3L * PlaneSize);
        _lab = scratch.Take<int>(LabLength(_directions)) + 8;
        _changes = scratch.Take<float>(ChangesLength(_directions)) + 8;
        _alike = scratch.Take<int>(AlikeLength(_directions));
        _values = scratch.Take<int>(ValuesLength(_directions)) + 8;
        _masks = scratch.Take<int>(9 * MaskLength);
        _colors = scratch.Take<int>(12 * MaskLength);
    }

    public static DemosaicPlan Plan(XTransFrame frame) =>
        new(
            frame.TileRows,
            4,
            DemosaicScratch.Bytes<ushort>(RowsLength(frame))
                + 2 * DemosaicScratch.Bytes<ushort>(SeamLength(frame))
                + DemosaicScratch.Bytes<ushort>(MosaicLength)
                + 2 * DemosaicScratch.Bytes<ushort>(PlaneSize)
                + DemosaicScratch.Bytes<ushort>(Directions(frame) * 3L * PlaneSize)
                + DemosaicScratch.Bytes<int>(LabLength(Directions(frame)))
                + DemosaicScratch.Bytes<float>(ChangesLength(Directions(frame)))
                + DemosaicScratch.Bytes<int>(AlikeLength(Directions(frame)))
                + DemosaicScratch.Bytes<int>(ValuesLength(Directions(frame)))
                + DemosaicScratch.Bytes<int>(9 * MaskLength)
                + DemosaicScratch.Bytes<int>(12 * MaskLength),
            scratch => new XTransWorker<TInt, TFloat>(frame, scratch)
        );

    public override bool Compute(int band, BandRunner runner)
    {
        _seam ^= 1;
        _frame.Seams[band] = (nint)_seams[_seam];
        for (int column = 0; column < _frame.TileColumns; column++)
        {
            if (!runner.Continue())
                return false;

            int needed = Math.Min(column + 2, _frame.TileColumns);
            if (band > 0 && !runner.Wait(() => _frame.Done[band - 1] >= needed))
                return false;

            InterpolateTile(band, column);
            runner.Change(() => _frame.Done[band]++);
        }

        int first = _frame.FirstRow(band);
        for (int y = first; y < _frame.FirstRow(band + 1); y++)
        {
            ushort* row = _rgb + (long)(y - first) * _source.Width * 3;
            BorderRule.Row(_source, y, Border, row);
            _source.Restore<TInt, TFloat>(y, row);
        }

        return true;
    }

    public override void Deliver(int band, RawRowReceiver receiver)
    {
        int first = _frame.FirstRow(band);
        int end = _frame.FirstRow(band + 1);
        for (int y = first; y < end; y += RawDemosaic.MaxBandRows)
        {
            int count = Math.Min(RawDemosaic.MaxBandRows, end - y);
            long at = (long)(y - first) * _source.Width * 3;
            receiver(y, count, new ReadOnlySpan<ushort>(_rgb + at, count * _source.Width * 3));
        }
    }

    private static int Directions(XTransFrame frame) => frame.Passes > 1 ? 8 : 4;

    private static long RowsLength(XTransFrame frame) => (long)Math.Min(MostRows, frame.Source.Height) * frame.Source.Width * 3;

    private static long SeamLength(XTransFrame frame) => (long)SeamRows * frame.Source.Width * 3;

    private static long MosaicLength => MosaicStride * (Side + 2 * MosaicMargin);

    private static long LabLength(int directions) => (long)LabRows * directions * 3 * Stride + 16;

    private static long ChangesLength(int directions) => (long)ChangeRows * directions * Stride + 16;

    private static long AlikeLength(int directions) => (long)AlikeRows * directions * Stride;

    private static long ValuesLength(int directions) => (long)Math.Max(directions, 3) * Stride + 16;

    private void InterpolateTile(int tileRow, int tileColumn)
    {
        var tile = new Tile(_source, _layout, tileRow, tileColumn);
        FillMasks(tile);
        LoadTile(tile);
        for (int r = 0; r < tile.Rows; r++)
            FirstGreen(tile, r);

        for (int pass = 0; pass < _frame.Passes; pass++)
        {
            int first = pass == 0 ? 0 : 4;
            if (pass == 1)
            {
                long bytes = 4L * 3 * PlaneSize * sizeof(ushort);
                Buffer.MemoryCopy(_planes, _planes + 4 * 3 * PlaneSize, bytes, bytes);
            }

            if (pass > 0)
            {
                for (int r = 2; r < tile.Rows - 2; r++)
                    LaterGreen(tile, r, first);
            }

            for (int r = 2; r < tile.Rows - 2; r++)
            {
                if (tile.Down(r) == 0)
                    AtSolitaryGreen(tile, r, first);
            }

            for (int r = 3; r < tile.Rows - 3; r++)
                AtOppositeColor(tile, r, first);
            for (int r = 2; r < tile.Rows - 2; r++)
            {
                if (tile.Down(r) != 0)
                    AtGreenBlock(tile, r, first);
            }
        }

        Choose(tile);
        if (tileRow + 1 < _frame.TileRows)
            KeepSeam(tile);
    }

    // The three places a column can have, inside each margin, and the red and blue columns of six rows.
    private void FillMasks(in Tile tile)
    {
        for (int x = 0; x < MaskLength; x++)
        {
            int right = (tile.Left + x - _layout.SolitaryColumn + 3) % 3;
            for (int margin = 0; margin < 3; margin++)
            {
                bool inside = x >= s_margins[margin] && x < tile.Columns - s_margins[margin];
                for (int place = 0; place < 3; place++)
                    _masks[(margin * 3 + place) * MaskLength + x] = inside && place == right ? -1 : 0;
            }

            for (int y = 0; y < 6; y++)
            {
                int color = _source.Pattern.ColorAt(tile.Left + x, y);
                _colors[y * 2 * MaskLength + x] = color == 0 ? -1 : 0;
                _colors[(y * 2 + 1) * MaskLength + x] = color == 2 ? -1 : 0;
            }
        }
    }

    private int* Mask(int margin, int right) => _masks + (margin * 3 + right) * MaskLength;

    private int* IsRed(in Tile tile, int r) => _colors + (tile.Top + r) % 6 * 2 * MaskLength;

    private int* IsBlue(in Tile tile, int r) => IsRed(tile, r) + MaskLength;

    private ushort* MosaicRow(int r) => _mosaic + (r + MosaicMargin) * MosaicStride + MosaicPad;

    private ushort* Plane(int direction, int color) => _planes + (direction * 3 + color) * PlaneSize;

    private int* LabRow(int direction, int r) => _lab + (r % LabRows * _directions + direction) * 3 * Stride;

    private float* ChangeRow(int direction, int r) => _changes + (r % ChangeRows * _directions + direction) * Stride;

    private int* AlikeRow(int direction, int r) => _alike + (r % AlikeRows * _directions + direction) * Stride;

    private int Step(int down, int right, int index, int stride)
    {
        (int rows, int columns) = _layout.Step(down, right, index);
        return rows * stride + columns;
    }

    private static void StoreWhere(TInt mask, TInt value, ushort* target) =>
        TInt.Store(TInt.Select(mask, value, TInt.Load(target)), target);

    private static TInt Clip(TInt value) => TInt.Max(TInt.Splat(0), TInt.Min(value, TInt.Splat(65535)));

    // The third of a number up to 2^20, the fraction dropped; a negative one gives 0 or less.
    private static TInt Third(TInt value) => TFloat.Truncate(TInt.ToFloat(value) * TFloat.Splat(1f / 3) + TFloat.Splat(1f / 6));

    private void LoadTile(in Tile tile)
    {
        for (int r = -MosaicMargin; r < tile.Rows + MosaicMargin; r++)
        {
            ushort* row = MosaicRow(r) - MosaicPad;
            _source.ReadRow<TInt, TFloat>(tile.Top + r, tile.Left - MosaicPad, MosaicStride, row);
        }

        for (int r = 0; r < tile.Rows; r++)
        {
            ushort* mosaic = MosaicRow(r);
            ushort* red = Plane(0, 0) + r * Stride;
            ushort* blue = Plane(0, 2) + r * Stride;
            int* isRed = IsRed(tile, r);
            int* isBlue = IsBlue(tile, r);
            for (int x = 0; x < tile.Columns; x += TInt.Count)
            {
                TInt own = TInt.Load(mosaic + x);
                TInt.Store(own & TInt.Load(isRed + x), red + x);
                TInt.Store(own & TInt.Load(isBlue + x), blue + x);
            }

            Limits(tile, r);
        }

        ReadNeighbours(tile);
    }

    // The least and the greatest green around each pair of samples of other colours that lie side by side: the first of
    // the two finds them for both.
    private void Limits(in Tile tile, int r)
    {
        int down = tile.Down(r);
        if (down == 0)
        {
            LimitsAt(r, 1, Hexagon(0, 1, 0), default);
            LimitsAt(r, 2, Hexagon(0, 1, -1), Hexagon(0, 2, 0));
        }
        else if (down == 1)
        {
            LimitsAt(r, 0, Hexagon(1, 0, 0), default);
        }
        else
        {
            LimitsAt(r, 0, Hexagon(1, 0, -MosaicStride), Hexagon(2, 0, 0));
        }
    }

    private Six Hexagon(int down, int right, int from)
    {
        var steps = new Six();
        for (int i = 0; i < 6; i++)
            steps[i] = from + Step(down, right, i, MosaicStride);
        return steps;
    }

    // The second of a pair looks around itself where the first found no green above 0; all of a pair of steps 0 is no pair.
    private void LimitsAt(int r, int right, Six around, Six second)
    {
        ushort* mosaic = MosaicRow(r);
        ushort* least = _least + r * Stride;
        ushort* most = _most + r * Stride;
        int* mask = Mask(0, right);
        bool paired = second[0] != 0;
        TInt one = TInt.Splat(1);
        for (int x = 0; x < Side; x += TInt.Count)
        {
            Extremes(mosaic + x, around, out TInt low, out TInt high);
            if (paired)
            {
                Extremes(mosaic + x, second, out _, out TInt own);
                high = TInt.Select(TInt.Less(high, one), own, high);
            }

            TInt where = TInt.Load(mask + x);
            StoreWhere(where, low, least + x);
            StoreWhere(where, high, most + x);
        }
    }

    private static void Extremes(ushort* at, Six steps, out TInt low, out TInt high)
    {
        low = high = TInt.Load(at + steps[0]);
        for (int i = 1; i < 6; i++)
        {
            TInt value = TInt.Load(at + steps[i]);
            low = TInt.Min(low, value);
            high = TInt.Max(high, value);
        }
    }

    // What the tiles above and to the left have written takes the place of the least green, and of nothing in red and blue.
    private void ReadNeighbours(in Tile tile)
    {
        int width = _source.Width;
        if (tile.Row > 0)
        {
            int from = Math.Max(0, 6 - tile.Left);
            int to = Math.Min(tile.Columns, width - 6 - tile.Left);
            ushort* seam = (ushort*)_frame.Seams[tile.Row - 1];
            for (int r = 0; r < SeamRows; r++)
                ReadResult(seam + ((long)r * width + tile.Left) * 3, r, from, to);
        }

        if (tile.Column > 0)
        {
            for (int r = tile.FirstRow; r < tile.EndRow; r++)
                ReadResult(ResultRow(tile, r) + tile.Left * 3, r, 0, XTransFrame.Inset);
        }
    }

    private void ReadResult(ushort* rgb, int r, int from, int to)
    {
        ushort* red = Plane(0, 0) + r * Stride;
        ushort* blue = Plane(0, 2) + r * Stride;
        ushort* least = _least + r * Stride;
        for (int x = from; x < to; x++)
        {
            red[x] = rgb[x * 3];
            least[x] = rgb[x * 3 + 1];
            blue[x] = rgb[x * 3 + 2];
        }
    }

    private ushort* ResultRow(in Tile tile, int r) => _rgb + (long)(tile.Top + r - _frame.FirstRow(tile.Row)) * _source.Width * 3;

    private void KeepSeam(in Tile tile)
    {
        long bytes = (tile.EndColumn - tile.FirstColumn) * 3L * sizeof(ushort);
        for (int r = 0; r < SeamRows; r++)
        {
            long at = (tile.Left + tile.FirstColumn) * 3L;
            ushort* target = _seams[_seam] + (long)r * _source.Width * 3 + at;
            Buffer.MemoryCopy(ResultRow(tile, XTransFrame.TileStep + r) + at, target, bytes, bytes);
        }
    }

    // Green along the rows, the columns and both diagonals; red and blue are the same in all four at first.
    private void FirstGreen(in Tile tile, int r)
    {
        long bytes = tile.Columns * sizeof(ushort);
        for (int direction = 0; direction < 4; direction++)
        {
            Buffer.MemoryCopy(MosaicRow(r), Plane(direction, 1) + r * Stride, bytes, bytes);
            if (direction == 0)
                continue;

            Buffer.MemoryCopy(Plane(0, 0) + r * Stride, Plane(direction, 0) + r * Stride, bytes, bytes);
            Buffer.MemoryCopy(Plane(0, 2) + r * Stride, Plane(direction, 2) + r * Stride, bytes, bytes);
        }

        int down = tile.Down(r);
        if (down == 0)
        {
            FirstGreenAt(tile, r, 0, 1);
            FirstGreenAt(tile, r, 0, 2);
        }
        else
        {
            FirstGreenAt(tile, r, down, 0);
        }
    }

    private void FirstGreenAt(in Tile tile, int r, int down, int right)
    {
        Six h = Hexagon(down, right, 0);
        ushort* mosaic = MosaicRow(r);
        ushort* least = _least + r * Stride;
        ushort* most = _most + r * Stride;
        int* mask = Mask(0, right);
        int swap = down == 0 ? 1 : 0;
        ushort* first = Plane(swap, 1) + r * Stride;
        ushort* second = Plane(1 ^ swap, 1) + r * Stride;
        ushort* third = Plane(2 ^ swap, 1) + r * Stride;
        ushort* fourth = Plane(3 ^ swap, 1) + r * Stride;
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            ushort* at = mosaic + x;
            TInt own = TInt.Load(at);
            TInt low = TInt.Load(least + x);
            TInt high = TInt.Load(most + x);
            TInt where = TInt.Load(mask + x);
            TInt across =
                (TInt.Load(at + h[1]) + TInt.Load(at + h[0])) * TInt.Splat(174)
                - (TInt.Load(at + 2 * h[1]) + TInt.Load(at + 2 * h[0])) * TInt.Splat(46);
            TInt along =
                TInt.Load(at + h[3]) * TInt.Splat(223)
                + TInt.Load(at + h[2]) * TInt.Splat(33)
                + (own - TInt.Load(at - h[2])) * TInt.Splat(92);
            StoreWhere(where, Limit(across >> 8, low, high), first + x);
            StoreWhere(where, Limit(along >> 8, low, high), second + x);
            StoreWhere(where, Limit(Diagonal(at, own, h[4]) >> 8, low, high), third + x);
            StoreWhere(where, Limit(Diagonal(at, own, h[5]) >> 8, low, high), fourth + x);
        }
    }

    private static TInt Diagonal(ushort* at, TInt own, int step) =>
        TInt.Load(at + step) * TInt.Splat(164)
        + TInt.Load(at - 2 * step) * TInt.Splat(92)
        + ((own << 1) - TInt.Load(at + 3 * step) - TInt.Load(at - 3 * step)) * TInt.Splat(33);

    private static TInt Limit(TInt value, TInt low, TInt high) => TInt.Max(low, TInt.Min(value, high));

    // Green again, from the interpolated values of nearer samples.
    private void LaterGreen(in Tile tile, int r, int first)
    {
        int down = tile.Down(r);
        for (int right = down == 0 ? 1 : 0; right < (down == 0 ? 3 : 1); right++)
        {
            for (int i = 3; i < 6; i++)
                LaterGreenAt(tile, r, right, first + ((i - 2) ^ (down == 0 ? 1 : 0)), Step(down, right, i, Stride));
        }
    }

    private void LaterGreenAt(in Tile tile, int r, int right, int direction, int step)
    {
        ushort* red = Plane(direction, 0) + r * Stride;
        ushort* green = Plane(direction, 1) + r * Stride;
        ushort* blue = Plane(direction, 2) + r * Stride;
        ushort* least = _least + r * Stride;
        ushort* most = _most + r * Stride;
        int* isRed = IsRed(tile, r);
        int* mask = Mask(1, right);
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TInt ownIsRed = TInt.Load(isRed + x);
            TInt own = Either(ownIsRed, red + x, blue + x);
            TInt near = TInt.Load(green + x + step) - Either(ownIsRed, red + x + step, blue + x + step);
            TInt far = TInt.Load(green + x - 2 * step) - Either(ownIsRed, red + x - 2 * step, blue + x - 2 * step);
            TInt value = Third(far + (near << 1) + own + (own << 1));
            StoreWhere(TInt.Load(mask + x), Limit(value, TInt.Load(least + x), TInt.Load(most + x)), green + x);
        }
    }

    private static TInt Either(TInt mask, ushort* then, ushort* otherwise) =>
        TInt.Select(mask, TInt.Load(then), TInt.Load(otherwise));

    // Red and blue at the solitary green samples: along the rows, along the columns, and on both diagonals' pictures along
    // the one of the two that changes less.
    private void AtSolitaryGreen(in Tile tile, int r, int first)
    {
        for (int direction = 0; direction < 4; direction++)
        {
            ushort* red = Plane(first + direction, 0) + r * Stride;
            ushort* green = Plane(first + direction, 1) + r * Stride;
            ushort* blue = Plane(first + direction, 2) + r * Stride;
            int* besideIsRed = IsRed(tile, r) + 1;
            int* mask = Mask(1, 0);
            for (int x = 0; x < tile.Columns; x += TInt.Count)
            {
                TInt isRed = TInt.Load(besideIsRed + x);
                TInt redValue;
                TInt blueValue;
                if (direction == 0)
                {
                    Across(red + x, green + x, blue + x, 1, isRed, out redValue, out blueValue, out _);
                }
                else if (direction == 1)
                {
                    Across(blue + x, green + x, red + x, Stride, isRed, out blueValue, out redValue, out _);
                }
                else
                {
                    Across(red + x, green + x, blue + x, 1, isRed, out redValue, out blueValue, out TFloat rows);
                    Across(
                        blue + x,
                        green + x,
                        red + x,
                        Stride,
                        isRed,
                        out TInt otherBlue,
                        out TInt otherRed,
                        out TFloat columns
                    );
                    TInt useRows = TFloat.Less(rows, columns);
                    redValue = TInt.Select(useRows, redValue, otherRed);
                    blueValue = TInt.Select(useRows, blueValue, otherBlue);
                }

                TInt where = TInt.Load(mask + x);
                StoreWhere(where, Clip(redValue >> 1), red + x);
                StoreWhere(where, Clip(blueValue >> 1), blue + x);
            }
        }
    }

    // Both colours along one axis: where nearIsA holds, the samples next to this one have colour a and those after them
    // colour b, elsewhere the other way round.
    private static void Across(
        ushort* a,
        ushort* green,
        ushort* b,
        int step,
        TInt nearIsA,
        out TInt valueA,
        out TInt valueB,
        out TFloat change
    )
    {
        TInt twice = TInt.Load(green) << 1;
        TInt before = Either(nearIsA, a - step, b - step);
        TInt after = Either(nearIsA, a + step, b + step);
        TInt greenBefore = TInt.Load(green - step);
        TInt greenAfter = TInt.Load(green + step);
        TInt bend = twice - greenAfter - greenBefore;
        TInt near = bend + after + before;
        TInt slope = greenAfter - greenBefore - after + before;
        change = Squares(slope, bend);

        before = Either(nearIsA, b - 2 * step, a - 2 * step);
        after = Either(nearIsA, b + 2 * step, a + 2 * step);
        greenBefore = TInt.Load(green - 2 * step);
        greenAfter = TInt.Load(green + 2 * step);
        bend = twice - greenAfter - greenBefore;
        TInt far = bend + after + before;
        slope = greenAfter - greenBefore - after + before;
        change += Squares(slope, bend);

        valueA = TInt.Select(nearIsA, near, far);
        valueB = TInt.Select(nearIsA, far, near);
    }

    private static TFloat Squares(TInt a, TInt b)
    {
        TFloat first = TInt.ToFloat(a);
        TFloat second = TInt.ToFloat(b);
        return first * first + second * second;
    }

    // Red at the blue samples and blue at the red ones.
    private void AtOppositeColor(in Tile tile, int r, int first)
    {
        int down = tile.Down(r);
        for (int right = down == 0 ? 1 : 0; right < (down == 0 ? 3 : 1); right++)
        {
            for (int direction = 0; direction < 4; direction++)
                OppositeColorAt(tile, r, down, right, first, direction);
        }
    }

    private void OppositeColorAt(in Tile tile, int r, int down, int right, int first, int direction)
    {
        int near = down == 0 ? 1 : Stride;
        int far = 3 * (down == 0 ? Stride : 1);
        bool either = direction == (down == 0 ? 1 : 0);
        ushort* red = Plane(first + direction, 0) + r * Stride;
        ushort* green = Plane(first + direction, 1) + r * Stride;
        ushort* blue = Plane(first + direction, 2) + r * Stride;
        int* isRed = IsRed(tile, r);
        int* isBlue = IsBlue(tile, r);
        int* mask = Mask(2, right);
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TInt ownIsRed = TInt.Load(isRed + x);
            TInt middle = TInt.Load(green + x);
            TInt value = Opposite(red + x, green + x, blue + x, middle, ownIsRed, near, out TInt nearChange);
            if (either)
            {
                TInt other = Opposite(red + x, green + x, blue + x, middle, ownIsRed, far, out TInt farChange);
                value = TInt.Select(TInt.Less(nearChange, farChange << 1), value, other);
            }

            TInt where = TInt.Load(mask + x);
            StoreWhere(where & TInt.Load(isBlue + x), value, red + x);
            StoreWhere(where & ownIsRed, value, blue + x);
        }
    }

    private static TInt Opposite(ushort* red, ushort* green, ushort* blue, TInt middle, TInt ownIsRed, int step, out TInt change)
    {
        TInt before = TInt.Load(green - step);
        TInt after = TInt.Load(green + step);
        change = TInt.Abs(middle - before) + TInt.Abs(middle - after);
        TInt sum = Either(ownIsRed, blue - step, red - step) + Either(ownIsRed, blue + step, red + step);
        return Clip((sum + (middle << 1) - before - after) >> 1);
    }

    // Red and blue in the blocks of four green samples.
    private void AtGreenBlock(in Tile tile, int r, int first)
    {
        int down = tile.Down(r);
        for (int right = 1; right < 3; right++)
        {
            for (int direction = 0; direction < 4; direction++)
            {
                (int rowsA, int columnsA) = _layout.Step(down, right, 2 * direction);
                (int rowsB, int columnsB) = _layout.Step(down, right, 2 * direction + 1);
                bool even = rowsA + rowsB == 0 && columnsA + columnsB == 0;
                GreenBlockAt(tile, r, right, first + direction, rowsA * Stride + columnsA, rowsB * Stride + columnsB, even);
            }
        }
    }

    private void GreenBlockAt(in Tile tile, int r, int right, int direction, int a, int b, bool even)
    {
        ushort* red = Plane(direction, 0) + r * Stride;
        ushort* green = Plane(direction, 1) + r * Stride;
        ushort* blue = Plane(direction, 2) + r * Stride;
        int* mask = Mask(1, right);
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TInt middle = TInt.Load(green + x);
            TInt nearer = TInt.Load(green + x + a);
            TInt bend = (middle << 1) - nearer - TInt.Load(green + x + b);
            TInt redValue = bend + TInt.Load(red + x + a) + TInt.Load(red + x + b);
            TInt blueValue = bend + TInt.Load(blue + x + a) + TInt.Load(blue + x + b);
            if (even)
            {
                redValue >>= 1;
                blueValue >>= 1;
            }
            else
            {
                TInt further = middle - nearer;
                redValue = Third(redValue + further + TInt.Load(red + x + a));
                blueValue = Third(blueValue + further + TInt.Load(blue + x + a));
            }

            TInt where = TInt.Load(mask + x);
            StoreWhere(where, Clip(redValue), red + x);
            StoreWhere(where, Clip(blueValue), blue + x);
        }
    }

    // The mean of the directions in which the colours around a sample change least. The distances need a few rows at a time.
    private void Choose(in Tile tile)
    {
        fixed (
            float* roots = CameraLab.Roots,
                matrix = _frame.Lab.Matrix
        )
        {
            for (int r = 2; r - 4 < tile.EndRow; r++)
            {
                for (int direction = 0; direction < _directions; direction++)
                {
                    if (r < tile.Rows - 2)
                        ToLab(tile, r, direction, roots, matrix);
                    if (r - 1 >= 3 && r - 1 < tile.Rows - 3)
                        ChangeAt(tile, r - 1, direction);
                }

                if (r - 2 >= 4 && r - 2 < tile.Rows - 4)
                    AlikeAt(tile, r - 2);
                else
                    new Span<int>(AlikeRow(0, r - 2), _directions * Stride).Clear();
                if (r - 4 >= tile.FirstRow)
                    ChooseAt(tile, r - 4);
            }
        }
    }

    private void ToLab(in Tile tile, int r, int direction, float* roots, float* matrix)
    {
        ushort* red = Plane(direction, 0) + r * Stride;
        ushort* green = Plane(direction, 1) + r * Stride;
        ushort* blue = Plane(direction, 2) + r * Stride;
        int* target = LabRow(direction, r);
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TFloat redValue = TInt.ToFloat(TInt.Load(red + x));
            TFloat greenValue = TInt.ToFloat(TInt.Load(green + x));
            TFloat blueValue = TInt.ToFloat(TInt.Load(blue + x));
            LabLanes<TInt, TFloat>.Convert(redValue, greenValue, blueValue, roots, matrix, out TInt l, out TInt a, out TInt b);
            TInt.Store(l, target + x);
            TInt.Store(a, target + Stride + x);
            TInt.Store(b, target + 2 * Stride + x);
        }
    }

    // How much a direction's colours bend along it.
    private void ChangeAt(in Tile tile, int r, int direction)
    {
        // The quotients of a lightness of at most 6400 by a small divisor, never on the wrong side of a whole number.
        const float OverA = 500f / 232 * (1 + 3e-7f);
        const float OverB = 500f / 580 * (1 + 3e-7f);
        int column = (direction & 3) switch
        {
            0 or 2 => 1,
            1 => 0,
            _ => -1,
        };
        int row = (direction & 3) == 0 ? 0 : 1;
        int* before = LabRow(direction, r - row) - column;
        int* middle = LabRow(direction, r);
        int* after = LabRow(direction, r + row) + column;
        float* target = ChangeRow(direction, r);
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TInt l = Bend(before + x, middle + x, after + x);
            TFloat lightness = TInt.ToFloat(l);
            TInt a = Bend(before + Stride + x, middle + Stride + x, after + Stride + x);
            TInt b = Bend(before + 2 * Stride + x, middle + 2 * Stride + x, after + 2 * Stride + x);
            a += TFloat.Truncate(lightness * TFloat.Splat(OverA));
            b -= TFloat.Truncate(lightness * TFloat.Splat(OverB));
            TFloat.Store(lightness * lightness + Squares(a, b), target + x);
        }
    }

    private static TInt Bend(int* before, int* middle, int* after) =>
        (TInt.Load(middle) << 1) - TInt.Load(after) - TInt.Load(before);

    // How many of the nine samples around each one change little in a direction, measured by the best direction there.
    private void AlikeAt(in Tile tile, int r)
    {
        const int Unmeasured = 4;
        for (int x = 0; x < tile.Columns; x += TInt.Count)
        {
            TFloat least = TFloat.Load(ChangeRow(0, r) + x);
            for (int direction = 1; direction < _directions; direction++)
                least = TFloat.Min(least, TFloat.Load(ChangeRow(direction, r) + x));
            TFloat.Store(least * TFloat.Splat(8), (float*)_values + x);
        }

        for (int direction = 0; direction < _directions; direction++)
        {
            float* above = ChangeRow(direction, r - 1);
            float* row = ChangeRow(direction, r);
            float* below = ChangeRow(direction, r + 1);
            int* target = AlikeRow(direction, r);
            for (int x = 0; x < tile.Columns; x += TInt.Count)
            {
                TFloat most = TFloat.Load((float*)_values + x);
                TInt count = Within(above + x, most) + Within(row + x, most) + Within(below + x, most);
                TInt.Store(TInt.Splat(0) - count, target + x);
            }

            new Span<int>(target, Unmeasured).Clear();
            new Span<int>(target + tile.Columns - Unmeasured, Unmeasured + 8).Clear();
        }
    }

    private static TInt Within(float* at, TFloat most) =>
        TFloat.LessOrEqual(TFloat.Load(at - 1), most)
        + TFloat.LessOrEqual(TFloat.Load(at), most)
        + TFloat.LessOrEqual(TFloat.Load(at + 1), most);

    private void ChooseAt(in Tile tile, int r)
    {
        for (int direction = 0; direction < _directions; direction++)
        {
            int* target = _values + direction * Stride;
            for (int x = 0; x < Stride; x += TInt.Count)
            {
                TInt sum = TInt.Load(AlikeRow(direction, r - 2) + x);
                for (int row = r - 1; row <= r + 2; row++)
                    sum += TInt.Load(AlikeRow(direction, row) + x);
                TInt.Store(sum, target + x);
            }
        }

        TInt* alike = stackalloc TInt[8];
        ushort* rgb = ResultRow(tile, r) + tile.Left * 3;
        int* values = stackalloc int[3 * 8];
        for (int x = tile.FirstColumn; x < tile.EndColumn; x += TInt.Count)
        {
            Mean(x, r, alike, out TInt red, out TInt green, out TInt blue);
            TInt.Store(red, values);
            TInt.Store(green, values + 8);
            TInt.Store(blue, values + 16);
            int count = Math.Min(TInt.Count, tile.EndColumn - x);
            for (int i = 0; i < count; i++)
            {
                rgb[(x + i) * 3] = (ushort)values[i];
                rgb[(x + i) * 3 + 1] = (ushort)values[8 + i];
                rgb[(x + i) * 3 + 2] = (ushort)values[16 + i];
            }
        }
    }

    private void Mean(int x, int r, TInt* alike, out TInt red, out TInt green, out TInt blue)
    {
        for (int direction = 0; direction < _directions; direction++)
        {
            int* sums = _values + direction * Stride + x;
            alike[direction] =
                TInt.Load(sums - 2) + TInt.Load(sums - 1) + TInt.Load(sums) + TInt.Load(sums + 1) + TInt.Load(sums + 2);
        }

        TInt zero = TInt.Splat(0);
        for (int direction = 0; direction < _directions - 4; direction++)
        {
            // The later pass's picture of a direction or the first one's, whichever is better; both when they are equal.
            TInt early = alike[direction];
            TInt late = alike[direction + 4];
            alike[direction] = TInt.Select(TInt.Less(early, late), zero, early);
            alike[direction + 4] = TInt.Select(TInt.Less(late, early), zero, late);
        }

        TInt most = alike[0];
        for (int direction = 1; direction < _directions; direction++)
            most = TInt.Max(most, alike[direction]);
        most -= most >> 3;

        TInt count = zero;
        red = green = blue = zero;
        for (int direction = 0; direction < _directions; direction++)
        {
            TInt taken = TInt.LessOrEqual(most, alike[direction]);
            count -= taken;
            red += TInt.Load(Plane(direction, 0) + r * Stride + x) & taken;
            green += TInt.Load(Plane(direction, 1) + r * Stride + x) & taken;
            blue += TInt.Load(Plane(direction, 2) + r * Stride + x) & taken;
        }

        TFloat divisor = TInt.ToFloat(count);
        red = TFloat.Truncate(TInt.ToFloat(red) / divisor);
        green = TFloat.Truncate(TInt.ToFloat(green) / divisor);
        blue = TFloat.Truncate(TInt.ToFloat(blue) / divisor);
    }

    [System.Runtime.CompilerServices.InlineArray(6)]
    private struct Six
    {
        private int _first;
    }

    // One tile: its place, its size, and the part of it that is its result, all of it counted from its corner.
    private readonly struct Tile
    {
        private readonly int _phase;

        public Tile(BalancedMosaic source, XTransLayout layout, int row, int column)
        {
            Row = row;
            Column = column;
            Top = XTransFrame.Start + row * XTransFrame.TileStep;
            Left = XTransFrame.Start + column * XTransFrame.TileStep;
            _phase = Top - layout.SolitaryRow + 3;
            (Rows, FirstRow, EndRow) = Extent(source.Height, Top);
            (Columns, FirstColumn, EndColumn) = Extent(source.Width, Left);
        }

        public int Row { get; }

        public int Column { get; }

        public int Top { get; }

        public int Left { get; }

        public int Rows { get; }

        public int Columns { get; }

        public int FirstRow { get; }

        public int EndRow { get; }

        public int FirstColumn { get; }

        public int EndColumn { get; }

        // How many rows a row of the tile is below a solitary green one, 0 to 2.
        public int Down(int r) => (_phase + r) % 3;

        // The last tile gives results up to six samples from the picture's edge, the others leave the next one its part.
        private static (int Length, int First, int End) Extent(int length, int start)
        {
            int size = Math.Min(Side, length - 3 - start);
            int end = length - start < Side + 4 ? length - start + 2 : size;
            return (size, Math.Min(start, XTransFrame.Inset), end - XTransFrame.Inset);
        }
    }
}
