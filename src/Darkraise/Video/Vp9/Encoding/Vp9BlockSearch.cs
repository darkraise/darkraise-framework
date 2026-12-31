using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Finds how squares of 64 x 64 pixels are cut into blocks and how each is made, and makes them.</summary>
/// <remarks>
/// Everything is weighed as the squares of the samples' errors and the bits together. What is found stands in the grid, the picture
/// and the values of the frame, and what is tried stands there too meanwhile, because a block is made from those beside it.
/// </remarks>
internal sealed partial class Vp9BlockSearch
{
    private const int Behind = 16,
        Stride = Vp9VectorSearch.Stride;

    private readonly Vp9FrameSearch _shared;
    private readonly Vp9Frame _frame;
    private readonly Vp9Grid _grid;
    private readonly Vp9Levels _levels;
    private readonly Vp9Costs _costs;
    private readonly Vp9SearchDepth _depth;
    private readonly Vp9Vectors _vectors;
    private readonly Vp9VectorSearch _search;
    private readonly Vp9Motion _motion = new();
    private readonly Vp9Within _within = new();
    private readonly Vp9Quantiser _quantiser = new();
    private readonly byte[] _leftCuts = new byte[8];
    private readonly byte[][] _leftValues = [new byte[Behind], new byte[Behind], new byte[Behind]];
    private readonly Saved[] _saved = [new(0), new(1), new(2), new(3)];
    private Vp9Block _none = Vp9Around.None;
    private int _firstColumn;

    // What 1/512 of a bit is worth, in squares of errors and as patterns of differences.
    private double _price;
    private double _patternPrice;

    internal Vp9BlockSearch(Vp9FrameSearch shared)
    {
        (_shared, _frame, _grid, _levels) = (shared, shared.Frame, shared.Frame.Grid, shared.Levels);
        (_costs, _depth) = (shared.Costs, shared.Depth);
        (_vectors, _search) = (new Vp9Vectors(_frame), new Vp9VectorSearch(_costs));
        _search.MostSample = (1 << _frame.Header.Format.Depth) - 1;
    }

    /// <summary>Begins a row of squares in a tile.</summary>
    internal void BeginRow(int firstColumn, int endColumn)
    {
        _firstColumn = firstColumn;
        _vectors.Begin(firstColumn, endColumn);
        Array.Clear(_leftCuts);
        foreach (byte[] values in _leftValues)
            Array.Clear(values);
    }

    /// <summary>Finds and makes the blocks of a square.</summary>
    /// <param name="row">Where it is, in steps of 8 pixels.</param>
    /// <param name="column">The same across.</param>
    internal void Search(int row, int column)
    {
        // The steps are eight times those of patterns of length 1.
        double step = _frame.StepsOf(0)[1] / 8.0;
        _price = 0.08 * step * step / Vp9Costs.Bit;
        _patternPrice = 0.2 * step / Vp9Costs.Bit;
        Array.Clear(_found);
        SearchSquare(row, column, 3);
    }

    // Tries all ways to cut a square of 8 x 8 (0) to 64 x 64 (3) pixels.
    private double SearchSquare(int row, int column, int size)
    {
        if (row >= _grid.Rows || column >= _grid.Columns)
            return 0;
        int half = 1 << size >> 1;
        bool hasLower = row + half < _grid.Rows,
            hasRight = column + half < _grid.Columns,
            isWhole = hasLower && hasRight;
        int context = (_leftCuts[row & 7] >> size & 1) * 2 + (_shared.AboveCuts[column] >> size & 1) + 4 * size;
        Saved saved = _saved[size];
        KeepContexts(saved.Before, row, column, size);
        double best = double.MaxValue;
        int bestCut = -1,
            lastCut = -1;
        bool isEasy = false;

        if (isWhole)
        {
            double cost = SearchBlock(row, column, 3 * size + 3);
            Take(0, cost);
            saved.Whole = cost;
            ref readonly Vp9Block block = ref _grid.Blocks[row * _grid.Columns + column];
            isEasy = block.IsEmpty && !block.IsWithin;
        }

        if (size == 0)
        {
            if (!isEasy && best > 30 * Vp9Costs.Bit * _price)
                TryQuarters();
        }
        else if (!isEasy || !isWhole)
        {
            RestoreContexts(saved.Before, row, column, size);
            double cost = 0;
            for (int i = 0; i < 4 && cost < best; i++)
                cost += SearchSquare(row + (i >> 1) * half, column + (i & 1) * half, size - 1);
            Take(3, cost);
            // Halves seldom help where a whole block or quarters are much better than the other.
            double ofWhole = saved.Whole;
            bool canBeHalves = !isWhole || _depth.HasHalves && cost < 1.12 * ofWhole && ofWhole < 1.12 * cost;
            if (canBeHalves && hasRight)
            {
                RestoreContexts(saved.Before, row, column, size);
                cost = SearchBlock(row, column, 3 * size + 2);
                if (hasLower && cost < best)
                    cost += SearchBlock(row + half, column, 3 * size + 2);
                Take(1, cost);
            }

            if (canBeHalves && hasLower)
            {
                RestoreContexts(saved.Before, row, column, size);
                cost = SearchBlock(row, column, 3 * size + 1);
                if (hasRight && cost < best)
                    cost += SearchBlock(row, column + half, 3 * size + 1);
                Take(2, cost);
            }
        }

        if (lastCut != bestCut)
            Restore(saved, row, column, size);
        if (bestCut != 3 || size == 0)
        {
            int parts = _grid.Blocks[row * _grid.Columns + column].Size;
            _shared.AboveCuts.AsSpan(column, 1 << size).Fill((byte)(15 << Vp9Sizes.Widths[parts] & 15));
            _leftCuts.AsSpan(row & 7, 1 << size).Fill((byte)(15 << Vp9Sizes.Heights[parts] & 15));
        }

        return best;

        void Take(int cut, double cost)
        {
            lastCut = cut;
            cost += _price * CostOfCut(context, cut, hasLower, hasRight);
            if (cost < best)
            {
                (best, bestCut) = (cost, cut);
                Keep(saved, row, column, size);
            }
        }

        void TryQuarters()
        {
            for (int parts = 0; parts < 3; parts++)
            {
                if (parts > 0 && !_depth.HasHalves)
                    break;
                RestoreContexts(saved.Before, row, column, size);
                Take(3 - parts, SearchParts(row, column, parts));
            }
        }
    }

    private int CostOfCut(int context, int cut, bool hasLower, bool hasRight)
    {
        if (hasLower && hasRight)
            return _costs.OfCut(context, cut);
        if (!hasLower && !hasRight)
            return 0;
        int odds = _frame.Header.IsStill
            ? Vp9Tables.KeyPartitions[3 * context + (hasRight ? 1 : 2)]
            : _frame.Odds.All[Vp9Odds.Cuts + 3 * context + (hasRight ? 1 : 2)];
        return Vp9Costs.Of(cut == 3 ? 256 - odds : odds);
    }

    // Finds how a block is made, and makes it.
    private double SearchBlock(int row, int column, int size)
    {
        Vp9Block block = default;
        (block.Size, block.Second, block.Filter) = ((byte)size, -1, Vp9Around.NoFilter);
        Vp9Around around = Place(row, column, size);
        double best = double.MaxValue;
        int side = 0;
        if (!_frame.Header.IsStill)
            SearchMoved(ref block, around, row, column, ref best, ref side);
        SearchWithin(ref block, around, row, column, ref best, ref side);
        return Make(ref block, around, row, column, side);
    }

    // Says for all places of a block which one it is, and gives what is around it.
    private Vp9Around Place(int row, int column, int size)
    {
        int width = Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1),
            height = Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1),
            place = row * _grid.Columns + column;
        for (int y = 0; y < Math.Min(height, _grid.Rows - row); y++)
            _grid.Places.AsSpan(place + y * _grid.Columns, Math.Min(width, _grid.Columns - column)).Fill(place);
        return new Vp9Around(ref _none, _grid, place, row > 0, column > _firstColumn);
    }

    private Span<byte> AboveOf(in Vp9Tile.Part part) => _shared.AboveValues[part.Plane].AsSpan(part.X >> 2, part.Width);

    private Span<byte> LeftOf(in Vp9Tile.Part part) => _leftValues[part.Plane].AsSpan(part.Y >> 2 & 15, part.Height);

    private void KeepContexts(Contexts to, int row, int column, int size)
    {
        int width = 1 << size;
        _shared.AboveCuts.AsSpan(column, width).CopyTo(to.AboveCuts);
        _leftCuts.AsSpan(row & 7, width).CopyTo(to.LeftCuts);
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            int shift = plane > 0 ? 0 : 1;
            _shared.AboveValues[plane].AsSpan(column << shift, width << shift).CopyTo(to.Above[plane]);
            _leftValues[plane].AsSpan((row & 7) << shift, width << shift).CopyTo(to.Left[plane]);
        }
    }

    private void RestoreContexts(Contexts from, int row, int column, int size)
    {
        int width = 1 << size;
        from.AboveCuts.AsSpan(0, width).CopyTo(_shared.AboveCuts.AsSpan(column));
        from.LeftCuts.AsSpan(0, width).CopyTo(_leftCuts.AsSpan(row & 7));
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            int shift = plane > 0 ? 0 : 1;
            from.Above[plane].AsSpan(0, width << shift).CopyTo(_shared.AboveValues[plane].AsSpan(column << shift));
            from.Left[plane].AsSpan(0, width << shift).CopyTo(_leftValues[plane].AsSpan((row & 7) << shift));
        }
    }

    // Keeps all that was found for a square.
    private void Keep(Saved to, int row, int column, int size)
    {
        KeepContexts(to.After, row, column, size);
        int width = 8 << size;
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = width >> shift,
                stride = _frame.Picture.Sizes[plane].Width;
            ReadOnlySpan<ushort> samples = _frame
                .Picture.Planes[plane]
                .AsSpan((row * 8 >> shift) * stride + (column * 8 >> shift));
            for (int y = 0; y < own; y++)
                samples.Slice(y * stride, own).CopyTo(to.Samples[plane].AsSpan(y * own));
            int place = _levels.PlaceOf(plane, column * 2 >> shift, row * 2 >> shift);
            _levels.Counts[plane].AsSpan(place, own * own >> 4).CopyTo(to.Counts[plane]);
            _levels.Values[plane].AsSpan(16 * place, own * own).CopyTo(to.Values[plane]);
        }

        int columns = Math.Min(1 << size, _grid.Columns - column),
            rows = Math.Min(1 << size, _grid.Rows - row);
        for (int y = 0; y < rows; y++)
        {
            int at = (row + y) * _grid.Columns + column;
            _grid.Blocks.AsSpan(at, columns).CopyTo(to.Blocks.AsSpan(y << size));
            _grid.Places.AsSpan(at, columns).CopyTo(to.Places.AsSpan(y << size));
        }
    }

    private void Restore(Saved from, int row, int column, int size)
    {
        RestoreContexts(from.After, row, column, size);
        int width = 8 << size;
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = width >> shift,
                stride = _frame.Picture.Sizes[plane].Width;
            Span<ushort> samples = _frame.Picture.Planes[plane].AsSpan((row * 8 >> shift) * stride + (column * 8 >> shift));
            for (int y = 0; y < own; y++)
                from.Samples[plane].AsSpan(y * own, own).CopyTo(samples[(y * stride)..]);
            int place = _levels.PlaceOf(plane, column * 2 >> shift, row * 2 >> shift);
            from.Counts[plane].AsSpan(0, own * own >> 4).CopyTo(_levels.Counts[plane].AsSpan(place));
            from.Values[plane].AsSpan(0, own * own).CopyTo(_levels.Values[plane].AsSpan(16 * place));
        }

        int columns = Math.Min(1 << size, _grid.Columns - column),
            rows = Math.Min(1 << size, _grid.Rows - row);
        for (int y = 0; y < rows; y++)
        {
            int at = (row + y) * _grid.Columns + column;
            from.Blocks.AsSpan(y << size, columns).CopyTo(_grid.Blocks.AsSpan(at));
            from.Places.AsSpan(y << size, columns).CopyTo(_grid.Places.AsSpan(at));
        }
    }

    /// <summary>What the blocks beside a square are told by.</summary>
    private sealed class Contexts(int size)
    {
        internal byte[] AboveCuts { get; } = new byte[1 << size];

        internal byte[] LeftCuts { get; } = new byte[1 << size];

        internal byte[][] Above { get; } = [new byte[2 << size], new byte[2 << size], new byte[2 << size]];

        internal byte[][] Left { get; } = [new byte[2 << size], new byte[2 << size], new byte[2 << size]];
    }

    /// <summary>The best that was found for a square so far.</summary>
    private sealed class Saved(int size)
    {
        internal Contexts Before { get; } = new(size);

        internal Contexts After { get; } = new(size);

        /// <summary>What it costs as one block.</summary>
        internal double Whole { get; set; }

        internal ushort[][] Samples { get; } =
        [new ushort[64 << 2 * size], new ushort[16 << 2 * size], new ushort[16 << 2 * size]];

        internal short[][] Values { get; } = [new short[64 << 2 * size], new short[16 << 2 * size], new short[16 << 2 * size]];

        internal ushort[][] Counts { get; } = [new ushort[4 << 2 * size], new ushort[1 << 2 * size], new ushort[1 << 2 * size]];

        internal Vp9Block[] Blocks { get; } = new Vp9Block[1 << 2 * size];

        internal int[] Places { get; } = new int[1 << 2 * size];
    }
}
