using Darkraise.Imaging;

namespace Darkraise.Video.Vp9;

/// <summary>Decodes tiles of a frame that lie on each other.</summary>
/// <remarks>After vp9_decodeframe.c, vp9_decodemv.c and vp9_detokenize.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed partial class Vp9Tile(Vp9Frame frame)
{
    private const int Behind = 16;

    private readonly byte[] _leftCuts = new byte[8];
    private readonly byte[][] _leftValues = [new byte[Behind], new byte[Behind], new byte[Behind]];
    private readonly Vp9Motion _motion = new();
    private readonly Vp9Within _within = new();
    private readonly Vp9Vectors _vectors = new(frame);
    private readonly int[] _values = new int[32 * 32];
    private byte[] _aboveCuts = [];
    private byte[][] _aboveValues =
    [
        [],
        [],
        [],
    ];
    private BoolReader _bits;
    private Vp9Block _none = Vp9Around.None;
    private Vp9Grid _grid = null!;
    private int _firstColumn;
    private int _endColumn;

    internal Vp9Counts Counts { get; } = new();

    /// <summary>Whether what was decoded since <see cref="Begin"/> is damaged.</summary>
    internal bool IsDamaged { get; private set; }

    /// <summary>Begins a frame.</summary>
    /// <param name="firstColumn">Where the tiles begin, in steps of 8 pixels.</param>
    /// <param name="endColumn">Where they end.</param>
    internal void Begin(int firstColumn, int endColumn)
    {
        (_firstColumn, _endColumn, _grid, IsDamaged) = (firstColumn, endColumn, frame.Grid, false);
        _vectors.Begin(firstColumn, endColumn);
        int columns = _grid.Columns + Behind;
        if (_aboveCuts.Length < columns)
        {
            _aboveCuts = new byte[columns];
            _aboveValues = [new byte[2 * columns], new byte[2 * columns], new byte[2 * columns]];
        }

        Array.Clear(_aboveCuts);
        foreach (byte[] values in _aboveValues)
            Array.Clear(values);
        if (frame.Header.Learns)
            Counts.Clear();
    }

    /// <summary>Decodes one tile.</summary>
    internal void Decode(int at, int length, int firstRow, int endRow)
    {
        if (IsDamaged)
            return;
        try
        {
            _bits = new BoolReader(frame.Data, at, length);
            // The first bit has to be 0.
            if (_bits.Read())
                throw Damaged();
            for (int row = firstRow; row < endRow; row += 8)
            {
                Array.Clear(_leftCuts);
                foreach (byte[] values in _leftValues)
                    Array.Clear(values);
                for (int column = _firstColumn; column < _endColumn; column += 8)
                    Cut(row, column, 3);
                if (_bits.IsOver)
                    throw Damaged();
            }
        }
        catch (MalformedFileException)
        {
            IsDamaged = true;
        }
    }

    private static MalformedFileException Damaged() => new("The values of a frame are damaged.");

    // Cuts a square of 8 x 8 pixels (0) to 64 x 64 (3) into blocks.
    private void Cut(int row, int column, int size)
    {
        if (row >= _grid.Rows || column >= _grid.Columns)
            return;
        int half = 1 << size >> 1;
        bool hasLower = row + half < _grid.Rows,
            hasRight = column + half < _grid.Columns;
        int context = (_leftCuts[row & 7] >> size & 1) * 2 + (_aboveCuts[column] >> size & 1) + 4 * size;
        ReadOnlySpan<byte> odds = frame.Header.IsStill
            ? Vp9Tables.KeyPartitions.Slice(3 * context, 3)
            : frame.Odds.All.AsSpan(Vp9Odds.Cuts + 3 * context, 3);
        int cut =
            hasLower && hasRight ? Vp9Trees.Read(ref _bits, Vp9Trees.Cuts, odds)
            : hasRight
                ? _bits.Read(odds[1]) ? 3
                    : 1
            : hasLower
                ? _bits.Read(odds[2]) ? 3
                    : 2
            : 3;
        Counts.Others[Vp9Counts.Cuts + 4 * context + cut]++;
        // Into none, two on each other, two beside each other, or four, which are cut again.
        int parts =
            3 * size
            + cut switch
            {
                0 => 3,
                1 => 2,
                2 => 1,
                _ => 0,
            };
        if (size == 0)
        {
            Make(row, column, parts);
        }
        else if (cut == 3)
        {
            Cut(row, column, size - 1);
            Cut(row, column + half, size - 1);
            Cut(row + half, column, size - 1);
            Cut(row + half, column + half, size - 1);
            return;
        }
        else
        {
            Make(row, column, parts);
            if (cut == 1 && hasLower)
                Make(row + half, column, parts);
            else if (cut == 2 && hasRight)
                Make(row, column + half, parts);
        }

        _aboveCuts.AsSpan(column, 1 << size).Fill((byte)(15 << Vp9Sizes.Widths[parts] & 15));
        _leftCuts.AsSpan(row & 7, 1 << size).Fill((byte)(15 << Vp9Sizes.Heights[parts] & 15));
    }

    private void Make(int row, int column, int size)
    {
        Vp9Format format = frame.Header.Format;
        // Colours that would be four times as high as wide, or as wide as high.
        if (size > Vp9Sizes.Smallest && format.IsHalfWide != format.IsHalfHigh && size % 3 == (format.IsHalfWide ? 1 : 2))
            throw Damaged();
        int width = Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1),
            height = Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1),
            place = row * _grid.Columns + column;
        int seenWidth = Math.Min(width, _grid.Columns - column),
            seenHeight = Math.Min(height, _grid.Rows - row);
        for (int y = 0; y < seenHeight; y++)
            _grid.Places.AsSpan(place + y * _grid.Columns, seenWidth).Fill(place);

        ref Vp9Block block = ref _grid.Blocks[place];
        block.Size = (byte)size;
        block.IsSegmentGuessed = false;
        var around = new Vp9Around(ref _none, _grid, place, row > 0, column > _firstColumn);
        if (frame.Header.IsStill)
            ReadStill(ref block, around, place, seenWidth, seenHeight);
        else
            ReadMoving(ref block, around, row, column, seenWidth, seenHeight);
        block.Level = (byte)frame.LevelOf(block);

        bool hasValues = false;
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            int acrossShift = plane > 0 && format.IsHalfWide ? 1 : 0,
                downShift = plane > 0 && format.IsHalfHigh ? 1 : 0;
            Part part = PartOf(frame, size, plane, row, column);
            if (block.IsEmpty)
            {
                AboveOf(part).Clear();
                LeftOf(part).Clear();
            }

            int transform = plane == 0 ? block.Transform : Vp9Sizes.ColourTransform(block, format);
            if (block.IsWithin)
                MakeWithin(ref block, part, transform, around.HasAbove, around.HasLeft);
            else
                hasValues |= MakeMoved(ref block, part, transform, row, column, acrossShift, downShift);
        }

        if (!block.IsWithin && !block.IsEmpty && size >= Vp9Sizes.Smallest && !hasValues)
            block.IsEmpty = true;
    }

    /// <summary>Tells where the samples of a block are in a plane.</summary>
    internal static Part PartOf(Vp9Frame frame, int size, int plane, int row, int column)
    {
        Vp9Format format = frame.Header.Format;
        int acrossShift = plane > 0 && format.IsHalfWide ? 1 : 0,
            downShift = plane > 0 && format.IsHalfHigh ? 1 : 0,
            width = Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1),
            height = Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1);
        return new Part(
            plane,
            column * 8 >> acrossShift,
            row * 8 >> downShift,
            2 * width >> acrossShift,
            2 * height >> downShift,
            2 * (frame.Grid.Columns - column) >> acrossShift,
            2 * (frame.Grid.Rows - row) >> downShift
        );
    }

    /// <summary>Tells which kind of transform the samples of a block have, a step of four at a time.</summary>
    internal static int KindOf(in Vp9Block block, int plane, int transform, int x, int y, bool isLossless) =>
        !block.IsWithin || plane > 0 || transform == 3 || isLossless
            ? 0
            : Vp9Within.KindOf(block.Size < Vp9Sizes.Smallest ? block.Modes[2 * y + x] : block.Mode);

    private Span<byte> AboveOf(in Part part) => _aboveValues[part.Plane].AsSpan(part.X >> 2, part.Width);

    private Span<byte> LeftOf(in Part part) => _leftValues[part.Plane].AsSpan(part.Y >> 2 & 15, part.Height);

    private void MakeWithin(ref Vp9Block block, in Part part, int transform, bool hasAbove, bool hasLeft)
    {
        Picture<ushort> picture = frame.Picture;
        int stride = picture.Sizes[part.Plane].Width,
            step = 1 << transform;
        Span<ushort> samples = picture.Planes[part.Plane];
        (int width, int height) = SeenSize(part.Plane);
        for (int y = 0; y < Math.Min(part.Height, part.SeenHeight); y += step)
        {
            for (int x = 0; x < Math.Min(part.Width, part.SeenWidth); x += step)
            {
                int mode =
                    part.Plane > 0 ? block.ColourMode
                    : block.Size < Vp9Sizes.Smallest ? block.Modes[2 * y + x]
                    : block.Mode;
                int left = part.X + 4 * x,
                    top = part.Y + 4 * y;
                _within.Make(
                    samples,
                    stride,
                    left,
                    top,
                    width,
                    height,
                    transform,
                    mode,
                    y > 0 || hasAbove,
                    x > 0 || hasLeft,
                    x + step < part.Width,
                    frame.Header.Format.Depth
                );
                if (block.IsEmpty)
                    continue;
                int kind = KindOf(block, part.Plane, transform, x, y, frame.Header.IsLossless);
                AddValues(ref block, part, x, y, transform, kind, samples[(top * stride + left)..], stride);
            }
        }
    }

    private bool MakeMoved(ref Vp9Block block, in Part part, int transform, int row, int column, int acrossShift, int downShift)
    {
        Picture<ushort> picture = frame.Picture;
        int stride = picture.Sizes[part.Plane].Width;
        _motion.Make(frame, block, part, row, column, acrossShift, downShift);
        if (block.IsEmpty)
            return false;
        Span<ushort> samples = picture.Planes[part.Plane];
        bool hasValues = false;
        int step = 1 << transform;
        for (int y = 0; y < Math.Min(part.Height, part.SeenHeight); y += step)
        {
            for (int x = 0; x < Math.Min(part.Width, part.SeenWidth); x += step)
                hasValues |= AddValues(
                    ref block,
                    part,
                    x,
                    y,
                    transform,
                    0,
                    samples[((part.Y + 4 * y) * stride + part.X + 4 * x)..],
                    stride
                );
        }

        return hasValues;
    }

    // How many samples of a plane are decoded: whole blocks of 8 x 8 pixels.
    private (int Width, int Height) SeenSize(int plane)
    {
        Vp9Format format = frame.Header.Format;
        return (
            8 * _grid.Columns >> (plane > 0 && format.IsHalfWide ? 1 : 0),
            8 * _grid.Rows >> (plane > 0 && format.IsHalfHigh ? 1 : 0)
        );
    }

    /// <summary>The part of a block in one plane: where it is in samples, and its size and that up to the edge, in steps of four.</summary>
    internal readonly record struct Part(int Plane, int X, int Y, int Width, int Height, int SeenWidth, int SeenHeight);
}
