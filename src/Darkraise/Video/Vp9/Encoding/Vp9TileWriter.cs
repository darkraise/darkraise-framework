namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Writes the blocks of a tile, which are in the grid of a frame, as <see cref="Vp9Tile"/> reads them.</summary>
/// <remarks>After vp9_bitstream.c and vp9_tokenize.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9TileWriter
{
    private const int Behind = 16;

    private readonly Vp9Frame _frame;
    private readonly Vp9Levels _levels;
    private readonly Vp9Grid _grid;
    private readonly Vp9Vectors _vectors;
    private readonly byte[] _leftCuts = new byte[8];
    private readonly byte[][] _leftValues = [new byte[Behind], new byte[Behind], new byte[Behind]];
    private readonly byte[] _aboveCuts;
    private readonly byte[][] _aboveValues;
    private readonly byte[] _classes = new byte[32 * 32 + 1];
    private Vp9Block _none = Vp9Around.None;
    private int _firstColumn;
    private int _endColumn;

    internal Vp9TileWriter(Vp9Frame frame, Vp9Levels levels)
    {
        (_frame, _levels, _grid, _vectors) = (frame, levels, frame.Grid, new Vp9Vectors(frame));
        int columns = _grid.Columns + Behind;
        _aboveCuts = new byte[columns];
        _aboveValues = [new byte[2 * columns], new byte[2 * columns], new byte[2 * columns]];
    }

    /// <summary>What was in the tiles since it was cleared.</summary>
    internal Vp9Counts Counts { get; } = new();

    /// <summary>Counts what a tile has.</summary>
    internal void Count(int firstColumn, int endColumn)
    {
        var sink = new Vp9Counting();
        Walk(ref sink, firstColumn, endColumn);
    }

    /// <summary>Writes it.</summary>
    internal void Write(BoolWriter writer, int firstColumn, int endColumn)
    {
        writer.Begin();
        writer.Write(false, 128);
        var sink = new Vp9Writing(writer);
        Walk(ref sink, firstColumn, endColumn);
        writer.Finish();
    }

    private void Walk<TSink>(ref TSink sink, int firstColumn, int endColumn)
        where TSink : IVp9Sink
    {
        (_firstColumn, _endColumn) = (firstColumn, endColumn);
        _vectors.Begin(firstColumn, endColumn);
        Array.Clear(_aboveCuts);
        foreach (byte[] values in _aboveValues)
            Array.Clear(values);
        for (int row = 0; row < _grid.Rows; row += 8)
        {
            Array.Clear(_leftCuts);
            foreach (byte[] values in _leftValues)
                Array.Clear(values);
            for (int column = firstColumn; column < endColumn; column += 8)
                Cut(ref sink, row, column, 3);
        }
    }

    private void Cut<TSink>(ref TSink sink, int row, int column, int size)
        where TSink : IVp9Sink
    {
        if (row >= _grid.Rows || column >= _grid.Columns)
            return;
        int half = 1 << size >> 1,
            parts = _grid.Blocks[_grid.Places[row * _grid.Columns + column]].Size,
            cut = parts > 3 * size ? 3 * size + 3 - parts : 3;
        bool hasLower = row + half < _grid.Rows,
            hasRight = column + half < _grid.Columns;
        int context = (_leftCuts[row & 7] >> size & 1) * 2 + (_aboveCuts[column] >> size & 1) + 4 * size;
        ReadOnlySpan<byte> odds = _frame.Header.IsStill
            ? Vp9Tables.KeyPartitions.Slice(3 * context, 3)
            : _frame.Odds.All.AsSpan(Vp9Odds.Cuts + 3 * context, 3);
        if (hasLower && hasRight)
            Vp9Parts.WriteTree(ref sink, Vp9Trees.Cuts, odds, cut);
        else if (hasRight)
            sink.Write(cut == 3, odds[1]);
        else if (hasLower)
            sink.Write(cut == 3, odds[2]);
        Counts.Others[Vp9Counts.Cuts + 4 * context + cut]++;
        if (cut == 3 && size > 0)
        {
            Cut(ref sink, row, column, size - 1);
            Cut(ref sink, row, column + half, size - 1);
            Cut(ref sink, row + half, column, size - 1);
            Cut(ref sink, row + half, column + half, size - 1);
            return;
        }

        Write(ref sink, row, column);
        if (size > 0 && cut == 1 && hasLower)
            Write(ref sink, row + half, column);
        else if (size > 0 && cut == 2 && hasRight)
            Write(ref sink, row, column + half);
        _aboveCuts.AsSpan(column, 1 << size).Fill((byte)(15 << Vp9Sizes.Widths[parts] & 15));
        _leftCuts.AsSpan(row & 7, 1 << size).Fill((byte)(15 << Vp9Sizes.Heights[parts] & 15));
    }

    private void Write<TSink>(ref TSink sink, int row, int column)
        where TSink : IVp9Sink
    {
        int place = row * _grid.Columns + column;
        ref readonly Vp9Block block = ref _grid.Blocks[place];
        var around = new Vp9Around(ref _none, _grid, place, row > 0, column > _firstColumn);
        Vp9Header header = _frame.Header;
        WriteChoice(ref sink, Vp9Odds.Empty, Vp9Counts.Empty, around.EmptyContext, block.IsEmpty);
        if (header.IsStill)
        {
            WriteTransform(ref sink, block, around);
            WriteStill(ref sink, block, around);
        }
        else
        {
            WriteChoice(ref sink, Vp9Odds.Moved, Vp9Counts.Moved, around.MovedContext(), !block.IsWithin);
            if (!block.IsEmpty || block.IsWithin)
                WriteTransform(ref sink, block, around);
            if (block.IsWithin)
                WriteWithin(ref sink, block);
            else
                WriteMoved(ref sink, block, around, row, column);
        }

        WriteValues(ref sink, block, row, column);
    }

    private static void WriteStill<TSink>(ref TSink sink, in Vp9Block block, in Vp9Around around)
        where TSink : IVp9Sink
    {
        for (int part = 0; part < 4; part++)
        {
            if (!Vp9Sizes.IsOwnPart(block.Size, part, out _))
                continue;
            int context = around.ModeAbove(block, part) * 10 + around.ModeLeft(block, part);
            Vp9Parts.WriteTree(ref sink, Vp9Trees.Within, Vp9Tables.KeyBrightModes.Slice(context * 9, 9), block.Modes[part]);
        }

        Vp9Parts.WriteTree(ref sink, Vp9Trees.Within, Vp9Tables.KeyColourModes.Slice(block.Mode * 9, 9), block.ColourMode);
    }

    private void WriteWithin<TSink>(ref TSink sink, in Vp9Block block)
        where TSink : IVp9Sink
    {
        int group = Math.Min(block.Size / 3, 3);
        for (int part = 0; part < 4; part++)
        {
            if (Vp9Sizes.IsOwnPart(block.Size, part, out _))
                WriteTree(ref sink, Vp9Trees.Within, Vp9Odds.BrightModes, Vp9Counts.BrightModes, group, block.Modes[part]);
        }

        WriteTree(ref sink, Vp9Trees.Within, Vp9Odds.ColourModes, Vp9Counts.ColourModes, block.Mode, block.ColourMode);
    }

    private void WriteChoice<TSink>(ref TSink sink, int odds, int counts, int context, bool value)
        where TSink : IVp9Sink
    {
        sink.Write(value, _frame.Odds.All[odds + context]);
        Counts.Others[counts + 2 * context + (value ? 1 : 0)]++;
    }

    private void WriteTree<TSink>(ref TSink sink, ReadOnlySpan<sbyte> tree, int odds, int counts, int context, int value)
        where TSink : IVp9Sink
    {
        int decisions = tree.Length / 2;
        Vp9Parts.WriteTree(ref sink, tree, _frame.Odds.All.AsSpan(odds + decisions * context, decisions), value);
        Counts.Others[counts + (decisions + 1) * context + value]++;
    }

    private void WriteTransform<TSink>(ref TSink sink, in Vp9Block block, in Vp9Around around)
        where TSink : IVp9Sink
    {
        if (_frame.Modes.Transform != Vp9Header.ChosenTransform || block.Size < Vp9Sizes.Smallest)
            return;
        int most = Vp9Sizes.Transform(block.Size),
            context = around.TransformContext(most);
        (int odds, int counts) = most switch
        {
            1 => (Vp9Odds.Transforms8, Vp9Counts.Transforms8),
            2 => (Vp9Odds.Transforms16, Vp9Counts.Transforms16),
            _ => (Vp9Odds.Transforms32, Vp9Counts.Transforms32),
        };
        for (int i = 0; i < Math.Min(block.Transform + 1, most); i++)
            sink.Write(block.Transform > i, _frame.Odds.All[odds + context * most + i]);
        Counts.Others[counts + context * (most + 1) + block.Transform]++;
    }

    private void WriteMoved<TSink>(ref TSink sink, in Vp9Block block, in Vp9Around around, int row, int column)
        where TSink : IVp9Sink
    {
        WriteReferences(ref sink, block, around);
        int size = block.Size,
            context = _vectors.ContextOf(size, row, column),
            pictures = block.HasTwo ? 2 : 1;
        if (size >= Vp9Sizes.Smallest)
            WriteTree(ref sink, Vp9Trees.Moved, Vp9Odds.MovedModes, Vp9Counts.MovedModes, context, block.Mode - Vp9Mode.Nearest);
        if (_frame.Header.Filter == Vp9Header.ChosenFilter)
            WriteTree(ref sink, Vp9Trees.Filters, Vp9Odds.Filters, Vp9Counts.Filters, around.FilterContext(), block.Filter);
        for (int part = size >= Vp9Sizes.Smallest ? 3 : 0; part < 4; part++)
        {
            int mode = block.Mode;
            if (size < Vp9Sizes.Smallest)
            {
                if (!Vp9Sizes.IsOwnPart(size, part, out _))
                    continue;
                mode = block.Modes[part];
                WriteTree(ref sink, Vp9Trees.Moved, Vp9Odds.MovedModes, Vp9Counts.MovedModes, context, mode - Vp9Mode.Nearest);
            }

            if (mode != Vp9Mode.New)
                continue;
            for (int i = 0; i < pictures; i++)
            {
                _vectors.Find(block, row, column, i, false, -1, out Vector near, out _);
                near = _vectors.Coarser(near);
                Vector own = block.Vectors[2 * part + i];
                (int down, int across) = (own.Y - near.Y, own.X - near.X);
                bool isFine = _frame.Header.HasFinePrecision && Vp9Vectors.CanBeFine(near);
                Vp9Parts.WriteVector(ref sink, _frame.Odds.All, down, across, isFine);
                Counts.Count(down, across);
            }
        }
    }

    private void WriteReferences<TSink>(ref TSink sink, in Vp9Block block, in Vp9Around around)
        where TSink : IVp9Sink
    {
        Vp9FrameModes modes = _frame.Modes;
        if (modes.Pairs == Vp9Pairs.Some)
            WriteChoice(ref sink, Vp9Odds.Pairs, Vp9Counts.Pairs, around.PairContext(modes), block.HasTwo);
        if (block.HasTwo)
        {
            bool isFixedSecond = _frame.Header.IsLater[modes.Fixed];
            int other = isFixedSecond ? block.First : block.Second,
                context = around.PairReferenceContext(modes, isFixedSecond);
            WriteChoice(ref sink, Vp9Odds.PairReferences, Vp9Counts.PairReferences, context, other == modes.SecondOther);
            return;
        }

        WriteChoice(ref sink, Vp9Odds.References, Vp9Counts.References, 2 * around.LastContext(), block.First != 1);
        if (block.First != 1)
        {
            int context = 2 * around.GoldenContext() + 1;
            WriteChoice(ref sink, Vp9Odds.References, Vp9Counts.References, context, block.First == 3);
        }
    }

    private void WriteValues<TSink>(ref TSink sink, in Vp9Block block, int row, int column)
        where TSink : IVp9Sink
    {
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
        {
            Vp9Tile.Part part = Vp9Tile.PartOf(_frame, block.Size, plane, row, column);
            Span<byte> above = _aboveValues[plane].AsSpan(part.X >> 2),
                left = _leftValues[plane].AsSpan(part.Y >> 2 & 15);
            if (block.IsEmpty)
            {
                above[..part.Width].Clear();
                left[..part.Height].Clear();
                continue;
            }

            int size = plane == 0 ? block.Transform : Vp9Sizes.ColourTransform(block, _frame.Header.Format),
                step = 1 << size;
            for (int y = 0; y < Math.Min(part.Height, part.SeenHeight); y += step)
            {
                for (int x = 0; x < Math.Min(part.Width, part.SeenWidth); x += step)
                {
                    int place = _levels.PlaceOf(plane, (part.X >> 2) + x, (part.Y >> 2) + y),
                        count = _levels.Counts[plane][place],
                        context = Vp9Tile.ContextOf(above.Slice(x, step), left.Slice(y, step)),
                        kind = Vp9Tile.KindOf(block, plane, size, x, y, _frame.Header.IsLossless);
                    ReadOnlySpan<short> values = _levels.Values[plane].AsSpan(16 * place, 16 << 2 * size);
                    WriteValues(ref sink, values, count, size, plane > 0, block.IsWithin, kind, context);
                    Vp9Tile.KeepContexts(part, x, y, step, count > 0, above, left);
                }
            }
        }
    }

    private void WriteValues<TSink>(
        ref TSink sink,
        ReadOnlySpan<short> values,
        int count,
        int size,
        bool isColour,
        bool isWithin,
        int kind,
        int context
    )
        where TSink : IVp9Sink
    {
        int first = (size * 2 + (isColour ? 1 : 0)) * 2 + (isWithin ? 0 : 1),
            depth = _frame.Header.Format.Depth;
        ReadOnlySpan<byte> odds = _frame.Odds.All.AsSpan(first * 6 * 6 * 3, 6 * 6 * 3);
        Span<int> counts = Counts.Coefficients.AsSpan(first * 6 * 6 * Vp9Counts.PerContext, 6 * 6 * Vp9Counts.PerContext);
        Vp9Order order = Vp9Scans.Of(size, kind);
        ReadOnlySpan<short> places = order.Places,
            neighbours = order.Neighbours;
        Span<byte> classes = _classes;
        bool canEnd = true;
        for (int at = 0; at < values.Length; at++)
        {
            int own = 6 * Vp9Tile.BandOf(at, size) + context;
            ReadOnlySpan<byte> odd = odds.Slice(3 * own, 3);
            Span<int> count3 = counts.Slice(own * Vp9Counts.PerContext, Vp9Counts.PerContext);
            if (canEnd)
            {
                count3[4]++;
                sink.Write(at < count, odd[0]);
                if (at == count)
                {
                    count3[3]++;
                    return;
                }
            }

            int value = values[at],
                length = Math.Abs(value);
            canEnd = length != 0;
            classes[places[at]] = (byte)Vp9Parts.ClassOf(length);
            sink.Write(canEnd, odd[1]);
            count3[Math.Min(length, 2)]++;
            if (canEnd)
            {
                sink.Write(length > 1, odd[2]);
                if (length > 1)
                    Vp9Parts.WriteLarge(ref sink, length, Vp9Tables.Tails.Slice((odd[2] - 1) * 8, 8), depth);
                sink.Write(value < 0, 128);
            }

            context = Vp9Tile.ContextOf(classes, neighbours, at + 1);
        }
    }
}
