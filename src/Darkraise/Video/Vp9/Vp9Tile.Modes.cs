namespace Darkraise.Video.Vp9;

internal sealed partial class Vp9Tile
{
    private void ReadStill(ref Vp9Block block, in Vp9Around around, int place, int width, int height)
    {
        Vp9Header header = frame.Header;
        block.Segment = 0;
        if (header.HasSegments)
        {
            if (header.ChangesSegments)
            {
                block.Segment = (byte)Vp9Trees.Read(ref _bits, Vp9Trees.Segments, header.SegmentOdds);
                KeepSegment(block.Segment, place, width, height);
            }
            else
            {
                CopySegments(place, width, height);
            }
        }

        ReadEmpty(ref block, around);
        block.Transform = (byte)ReadTransform(block, around, true);
        (block.First, block.Second, block.Filter) = (0, -1, Vp9Around.NoFilter);
        for (int part = 0; part < 4; part++)
        {
            if (!Vp9Sizes.IsOwnPart(block.Size, part, out int same))
            {
                block.Modes[part] = block.Modes[same];
                continue;
            }

            int above = around.ModeAbove(block, part),
                left = around.ModeLeft(block, part);
            block.Modes[part] = (byte)
                Vp9Trees.Read(ref _bits, Vp9Trees.Within, Vp9Tables.KeyBrightModes.Slice((above * 10 + left) * 9, 9));
        }

        block.Mode = block.Modes[3];
        block.ColourMode = (byte)Vp9Trees.Read(ref _bits, Vp9Trees.Within, Vp9Tables.KeyColourModes.Slice(block.Mode * 9, 9));
    }

    private void ReadMoving(ref Vp9Block block, in Vp9Around around, int row, int column, int width, int height)
    {
        int place = row * _grid.Columns + column;
        ReadSegment(ref block, around, place, width, height);
        ReadEmpty(ref block, around);
        bool isMoved = frame.Header.Has(block.Segment, Vp9Header.OwnReference)
            ? frame.Header.ValueOf(block.Segment, Vp9Header.OwnReference) != 0
            : ReadChoice(Vp9Odds.Moved, Vp9Counts.Moved, around.MovedContext());
        block.Transform = (byte)ReadTransform(block, around, !block.IsEmpty || !isMoved);
        if (isMoved)
        {
            ReadReferences(ref block, around);
            ReadVectors(ref block, around, row, column);
        }
        else
        {
            (block.First, block.Second, block.Filter) = (0, -1, Vp9Around.NoFilter);
            int group = Math.Min(block.Size / 3, 3);
            for (int part = 0; part < 4; part++)
            {
                block.Modes[part] = Vp9Sizes.IsOwnPart(block.Size, part, out int same)
                    ? (byte)ReadWithin(Vp9Odds.BrightModes, Vp9Counts.BrightModes, group)
                    : block.Modes[same];
            }

            block.Mode = block.Modes[3];
            block.ColourMode = (byte)ReadWithin(Vp9Odds.ColourModes, Vp9Counts.ColourModes, block.Mode);
        }

        var trace = new Vp9Grid.Trace(block.FirstVector, block.SecondVector, block.First, block.Second);
        for (int y = 0; y < height; y++)
            _grid.Traces.AsSpan(place + y * _grid.Columns, width).Fill(trace);
    }

    private void KeepSegment(int segment, int place, int width, int height)
    {
        for (int y = 0; y < height; y++)
            _grid.Segments.AsSpan(place + y * _grid.Columns, width).Fill((byte)segment);
    }

    private void CopySegments(int place, int width, int height)
    {
        for (int y = 0; y < height; y++, place += _grid.Columns)
            _grid.FormerSegments.AsSpan(place, width).CopyTo(_grid.Segments.AsSpan(place));
    }

    private void ReadSegment(ref Vp9Block block, in Vp9Around around, int place, int width, int height)
    {
        Vp9Header header = frame.Header;
        block.Segment = 0;
        if (!header.HasSegments)
            return;
        int guess = 7;
        for (int y = 0; y < height; y++)
        {
            foreach (byte segment in _grid.FormerSegments.AsSpan(place + y * _grid.Columns, width))
                guess = Math.Min(guess, segment);
        }

        if (!header.ChangesSegments)
        {
            CopySegments(place, width, height);
            block.Segment = (byte)guess;
            return;
        }

        if (header.GuessesSegments)
        {
            int context = around.GuessContext;
            block.IsSegmentGuessed = _bits.Read(header.GuessOdds[context]);
        }

        block.Segment = (byte)(block.IsSegmentGuessed ? guess : Vp9Trees.Read(ref _bits, Vp9Trees.Segments, header.SegmentOdds));
        KeepSegment(block.Segment, place, width, height);
    }

    private bool ReadChoice(int odds, int counts, int context)
    {
        bool value = _bits.Read(frame.Odds.All[odds + context]);
        Counts.Others[counts + 2 * context + (value ? 1 : 0)]++;
        return value;
    }

    private int ReadWithin(int odds, int counts, int context)
    {
        int mode = Vp9Trees.Read(ref _bits, Vp9Trees.Within, frame.Odds.All.AsSpan(odds + 9 * context, 9));
        Counts.Others[counts + 10 * context + mode]++;
        return mode;
    }

    private void ReadEmpty(ref Vp9Block block, in Vp9Around around)
    {
        int context = around.EmptyContext;
        block.IsEmpty =
            frame.Header.Has(block.Segment, Vp9Header.IsLeftOut) || ReadChoice(Vp9Odds.Empty, Vp9Counts.Empty, context);
    }

    private int ReadTransform(in Vp9Block block, in Vp9Around around, bool canChoose)
    {
        int most = Vp9Sizes.Transform(block.Size);
        if (!canChoose || frame.Modes.Transform != Vp9Header.ChosenTransform || block.Size < Vp9Sizes.Smallest)
            return Math.Min(most, frame.Modes.Transform);
        int context = around.TransformContext(most);
        (int odds, int counts) = most switch
        {
            1 => (Vp9Odds.Transforms8, Vp9Counts.Transforms8),
            2 => (Vp9Odds.Transforms16, Vp9Counts.Transforms16),
            _ => (Vp9Odds.Transforms32, Vp9Counts.Transforms32),
        };
        int transform = 0;
        while (transform < most && _bits.Read(frame.Odds.All[odds + context * most + transform]))
            transform++;
        Counts.Others[counts + context * (most + 1) + transform]++;
        return transform;
    }

    private void ReadReferences(ref Vp9Block block, in Vp9Around around)
    {
        Vp9Header header = frame.Header;
        Vp9FrameModes modes = frame.Modes;
        block.Second = -1;
        if (header.Has(block.Segment, Vp9Header.OwnReference))
        {
            block.First = (sbyte)header.ValueOf(block.Segment, Vp9Header.OwnReference);
        }
        else if (
            modes.Pairs == Vp9Pairs.All
            || modes.Pairs == Vp9Pairs.Some && ReadChoice(Vp9Odds.Pairs, Vp9Counts.Pairs, around.PairContext(modes))
        )
        {
            var other = (sbyte)(
                ReadChoice(
                    Vp9Odds.PairReferences,
                    Vp9Counts.PairReferences,
                    around.PairReferenceContext(modes, header.IsLater[modes.Fixed])
                )
                    ? modes.SecondOther
                    : modes.FirstOther
            );
            (block.First, block.Second) = header.IsLater[modes.Fixed] ? (other, (sbyte)modes.Fixed) : ((sbyte)modes.Fixed, other);
        }
        else if (!ReadChoice(Vp9Odds.References, Vp9Counts.References, 2 * around.LastContext()))
        {
            block.First = 1;
        }
        else
        {
            block.First = (sbyte)(ReadChoice(Vp9Odds.References, Vp9Counts.References, 2 * around.GoldenContext() + 1) ? 3 : 2);
        }

        if (!CanUse(block.First) || block.HasTwo && !CanUse(block.Second))
            throw Damaged();
    }

    private bool CanUse(int reference) => Vp9Header.Fits(frame.References[reference]!, frame.Header.Width, frame.Header.Height);

    private void ReadVectors(ref Vp9Block block, in Vp9Around around, int row, int column)
    {
        Vp9Header header = frame.Header;
        int size = block.Size,
            context = _vectors.ContextOf(size, row, column);
        int mode = Vp9Mode.Still;
        if (header.Has(block.Segment, Vp9Header.IsLeftOut))
        {
            if (size < Vp9Sizes.Smallest)
                throw Damaged();
        }
        else if (size >= Vp9Sizes.Smallest)
        {
            mode = ReadMoved(context);
        }

        block.Filter = (byte)(header.Filter == Vp9Header.ChosenFilter ? ReadFilter(around) : header.Filter);
        int pictures = block.HasTwo ? 2 : 1;
        Span<Vector> vectors = block.Vectors;
        if (size >= Vp9Sizes.Smallest)
        {
            Vector first = default,
                second = default;
            for (int i = 0; i < pictures && mode != Vp9Mode.Still; i++)
            {
                _vectors.Find(block, row, column, i, mode == Vp9Mode.Near, -1, out Vector nearest, out Vector near);
                Vector vector = _vectors.Coarser(mode == Vp9Mode.Near ? near : nearest);
                if (mode == Vp9Mode.New)
                    vector = ReadVector(vector);
                if (i == 0)
                    first = vector;
                else
                    second = vector;
            }

            for (int part = 0; part < 4; part++)
                (vectors[2 * part], vectors[2 * part + 1]) = (first, second);
        }
        else
        {
            Vector firstBest = default,
                secondBest = default;
            bool hasBest = false;
            vectors.Clear();
            for (int part = 0; part < 4; part++)
            {
                if (!Vp9Sizes.IsOwnPart(size, part, out int same))
                {
                    (vectors[2 * part], vectors[2 * part + 1]) = (vectors[2 * same], vectors[2 * same + 1]);
                    continue;
                }

                mode = ReadMoved(context);
                if (mode == Vp9Mode.New && !hasBest)
                {
                    _vectors.Find(block, row, column, 0, false, -1, out firstBest, out _);
                    firstBest = _vectors.Coarser(firstBest);
                    if (block.HasTwo)
                    {
                        _vectors.Find(block, row, column, 1, false, -1, out secondBest, out _);
                        secondBest = _vectors.Coarser(secondBest);
                    }

                    hasBest = true;
                }

                for (int i = 0; i < pictures; i++)
                {
                    vectors[2 * part + i] = mode switch
                    {
                        Vp9Mode.New => ReadVector(i == 0 ? firstBest : secondBest),
                        Vp9Mode.Still => default,
                        _ => _vectors.FindPart(block, row, column, i, mode == Vp9Mode.Near, part),
                    };
                }
            }
        }

        block.Mode = (byte)mode;
    }

    private int ReadMoved(int context)
    {
        int mode = Vp9Trees.Read(ref _bits, Vp9Trees.Moved, frame.Odds.All.AsSpan(Vp9Odds.MovedModes + 3 * context, 3));
        Counts.Others[Vp9Counts.MovedModes + 4 * context + mode]++;
        return Vp9Mode.Nearest + mode;
    }

    private int ReadFilter(in Vp9Around around)
    {
        int context = around.FilterContext();
        int filter = Vp9Trees.Read(ref _bits, Vp9Trees.Filters, frame.Odds.All.AsSpan(Vp9Odds.Filters + 2 * context, 2));
        Counts.Others[Vp9Counts.Filters + 3 * context + filter]++;
        return filter;
    }

    private Vector ReadVector(Vector near)
    {
        ReadOnlySpan<byte> odds = frame.Odds.All;
        bool isFine = frame.Header.HasFinePrecision && Vp9Vectors.CanBeFine(near);
        int directions = Vp9Trees.Read(ref _bits, Vp9Trees.Directions, odds.Slice(Vp9Odds.Directions, 3));
        int down = (directions & 2) != 0 ? ReadLength(odds.Slice(Vp9Odds.Down, Vp9Odds.Direction), isFine) : 0,
            across = (directions & 1) != 0 ? ReadLength(odds.Slice(Vp9Odds.Across, Vp9Odds.Direction), isFine) : 0;
        Counts.Count(down, across);
        (down, across) = (down + near.Y, across + near.X);
        if (Math.Abs(down) >= 1 << 14 || Math.Abs(across) >= 1 << 14)
            throw Damaged();
        return new Vector((short)across, (short)down);
    }

    private int ReadLength(ReadOnlySpan<byte> odds, bool isFine)
    {
        bool isNegative = _bits.Read(odds[Vp9Odds.Sign]);
        int length = Vp9Trees.Read(ref _bits, Vp9Trees.Lengths, odds.Slice(Vp9Odds.Lengths, 10)),
            whole = 0,
            size = 0;
        if (length == 0)
        {
            whole = _bits.Read(odds[Vp9Odds.Short]) ? 1 : 0;
        }
        else
        {
            for (int i = 0; i < length; i++)
                whole |= (_bits.Read(odds[Vp9Odds.Bits + i]) ? 1 : 0) << i;
            size = 2 << length + 2;
        }

        int quarter = Vp9Trees.Read(
            ref _bits,
            Vp9Trees.Quarters,
            odds.Slice(length == 0 ? Vp9Odds.ShortQuarters + 3 * whole : Vp9Odds.Quarters, 3)
        );
        bool eighth = !isFine || _bits.Read(odds[length == 0 ? Vp9Odds.ShortEighth : Vp9Odds.Eighth]);
        size += (whole << 3 | quarter << 1 | (eighth ? 1 : 0)) + 1;
        return isNegative ? -size : size;
    }
}
