namespace Darkraise.Video.Vp9;

internal sealed partial class Vp9Tile
{
    // Where blocks lie from which one takes its vector, for each size: across and down, in steps of 8 pixels.
    // csharpier-ignore
    private static ReadOnlySpan<sbyte> Looks =>
    [
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        0, -1, -1, 0, -1, -1, 0, -2, -2, 0, -1, -2, -2, -1, -2, -2,
        -1, 0, 0, -1, -1, 1, -1, -1, -2, 0, 0, -2, -1, -2, -2, -1,
        0, -1, -1, 0, 1, -1, -1, -1, 0, -2, -2, 0, -2, -1, -1, -2,
        0, -1, -1, 0, 1, -1, -1, 1, -1, -1, 0, -3, -3, 0, -3, -3,
        -1, 0, 0, -1, -1, 2, -1, -1, 1, -1, -3, 0, 0, -3, -3, -3,
        0, -1, -1, 0, 2, -1, -1, -1, -1, 1, 0, -3, -3, 0, -3, -3,
        1, -1, -1, 1, 2, -1, -1, 2, -1, -1, 0, -3, -3, 0, -3, -3,
        -1, 0, 0, -1, -1, 4, 2, -1, -1, -1, -3, 0, 0, -3, -1, 2,
        0, -1, -1, 0, 4, -1, -1, 2, -1, -1, 0, -3, -3, 0, 2, -1,
        3, -1, -1, 3, 4, -1, -1, 4, -1, -1, 0, -1, -1, 0, 6, -1,
    ];

    // Which odds a vector has, by what the two nearest blocks do.
    private static ReadOnlySpan<byte> MovedContexts => [2, 3, 4, 1, 3, 0, 0, 0, 0, 5, 5, 0, 5, 0, 0, 0, 0, 0, 6];

    // For each quarter of a block that of one to the left, and of one above, which touches it.
    private static ReadOnlySpan<byte> Touching => [1, 2, 1, 3, 3, 2, 3, 3];

    private void ReadStill(ref Vp9Block block, in Around around, int place, int width, int height)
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
        (block.First, block.Second, block.Filter) = (0, -1, NoFilter);
        for (int part = 0; part < 4; part++)
        {
            if (!IsOwnPart(block.Size, part, out int same))
            {
                block.Modes[part] = block.Modes[same];
                continue;
            }

            int above = part >= 2 ? block.Modes[part - 2]
                : around.HasAbove ? around.Above.Modes[part + 2]
                : Vp9Mode.Mean,
                left = (part & 1) != 0 ? block.Modes[part - 1]
                : around.HasLeft ? around.Left.Modes[part + 1]
                : Vp9Mode.Mean;
            block.Modes[part] = (byte)
                Vp9Trees.Read(ref _bits, Vp9Trees.Within, Vp9Tables.KeyBrightModes.Slice((above * 10 + left) * 9, 9));
        }

        block.Mode = block.Modes[3];
        block.ColourMode = (byte)Vp9Trees.Read(ref _bits, Vp9Trees.Within, Vp9Tables.KeyColourModes.Slice(block.Mode * 9, 9));
    }

    // Whether a quarter says something of its own; else it is as another.
    private static bool IsOwnPart(int size, int part, out int same)
    {
        same = size switch
        {
            0 => part,
            1 => part & 1,
            2 => part & 2,
            _ => 0,
        };
        return same == part;
    }

    private void ReadMoving(ref Vp9Block block, in Around around, int row, int column, int width, int height)
    {
        int place = row * _grid.Columns + column;
        ReadSegment(ref block, around, place, width, height);
        ReadEmpty(ref block, around);
        bool isMoved = frame.Header.Has(block.Segment, Vp9Header.OwnReference)
            ? frame.Header.ValueOf(block.Segment, Vp9Header.OwnReference) != 0
            : ReadChoice(Vp9Odds.Moved, Vp9Counts.Moved, MovedContext(around));
        block.Transform = (byte)ReadTransform(block, around, !block.IsEmpty || !isMoved);
        if (isMoved)
        {
            ReadReferences(ref block, around);
            ReadVectors(ref block, around, row, column);
        }
        else
        {
            (block.First, block.Second, block.Filter) = (0, -1, NoFilter);
            int group = Math.Min(block.Size / 3, 3);
            for (int part = 0; part < 4; part++)
            {
                block.Modes[part] = IsOwnPart(block.Size, part, out int same)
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

    private void ReadSegment(ref Vp9Block block, in Around around, int place, int width, int height)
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
            int context = (around.Above.IsSegmentGuessed ? 1 : 0) + (around.Left.IsSegmentGuessed ? 1 : 0);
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

    private void ReadEmpty(ref Vp9Block block, in Around around)
    {
        int context = (around.Above.IsEmpty ? 1 : 0) + (around.Left.IsEmpty ? 1 : 0);
        block.IsEmpty =
            frame.Header.Has(block.Segment, Vp9Header.IsLeftOut) || ReadChoice(Vp9Odds.Empty, Vp9Counts.Empty, context);
    }

    private int ReadTransform(in Vp9Block block, in Around around, bool canChoose)
    {
        int most = Vp9Sizes.Transform(block.Size);
        if (!canChoose || frame.Modes.Transform != Vp9Header.ChosenTransform || block.Size < Vp9Sizes.Smallest)
            return Math.Min(most, frame.Modes.Transform);
        int above = around.HasAbove && !around.Above.IsEmpty ? around.Above.Transform : most,
            left = around.HasLeft && !around.Left.IsEmpty ? around.Left.Transform : most;
        if (!around.HasLeft)
            left = above;
        if (!around.HasAbove)
            above = left;
        int context = above + left > most ? 1 : 0;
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

    private void ReadReferences(ref Vp9Block block, in Around around)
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
            || modes.Pairs == Vp9Pairs.Some && ReadChoice(Vp9Odds.Pairs, Vp9Counts.Pairs, PairContext(around))
        )
        {
            var other = (sbyte)(
                ReadChoice(Vp9Odds.PairReferences, Vp9Counts.PairReferences, PairReferenceContext(around))
                    ? modes.SecondOther
                    : modes.FirstOther
            );
            (block.First, block.Second) = header.IsLater[modes.Fixed] ? (other, (sbyte)modes.Fixed) : ((sbyte)modes.Fixed, other);
        }
        else if (!ReadChoice(Vp9Odds.References, Vp9Counts.References, 2 * LastContext(around)))
        {
            block.First = 1;
        }
        else
        {
            block.First = (sbyte)(ReadChoice(Vp9Odds.References, Vp9Counts.References, 2 * GoldenContext(around) + 1) ? 3 : 2);
        }

        if (!CanUse(block.First) || block.HasTwo && !CanUse(block.Second))
            throw Damaged();
    }

    private bool CanUse(int reference) => Vp9Header.Fits(frame.References[reference]!, frame.Header.Width, frame.Header.Height);

    private static int MovedContext(in Around around)
    {
        bool isAboveWithin = around.Above.IsWithin,
            isLeftWithin = around.Left.IsWithin;
        if (around.HasAbove && around.HasLeft)
            return isAboveWithin && isLeftWithin ? 3
                : isAboveWithin || isLeftWithin ? 1
                : 0;
        return around.HasAbove && isAboveWithin || around.HasLeft && isLeftWithin ? 2 : 0;
    }

    private int PairContext(in Around around)
    {
        int fixedOne = frame.Modes.Fixed;
        ref readonly Vp9Block above = ref around.Above,
            left = ref around.Left;
        if (!around.HasAbove && !around.HasLeft)
            return 1;
        if (!around.HasAbove || !around.HasLeft)
        {
            ref readonly Vp9Block one = ref around.One;
            return one.HasTwo ? 3
                : one.First == fixedOne ? 1
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return 4;
        if (!above.HasTwo && !left.HasTwo)
            return above.First == fixedOne != (left.First == fixedOne) ? 1 : 0;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        return 2 + (single.First == fixedOne || single.IsWithin ? 1 : 0);
    }

    private int PairReferenceContext(in Around around)
    {
        Vp9FrameModes modes = frame.Modes;
        bool isFixedSecond = frame.Header.IsLater[modes.Fixed];
        ref readonly Vp9Block above = ref around.Above,
            left = ref around.Left;
        if (!around.HasAbove && !around.HasLeft)
            return 2;
        if (!around.HasAbove || !around.HasLeft)
        {
            ref readonly Vp9Block one = ref around.One;
            if (one.IsWithin)
                return 2;
            return OtherOf(one) == modes.SecondOther ? 0
                : one.HasTwo ? 4
                : 3;
        }

        if (above.IsWithin && left.IsWithin)
            return 2;
        if (above.IsWithin || left.IsWithin)
            return OtherOf(above.IsWithin ? left : above) == modes.SecondOther ? 1 : 3;
        int aboveOther = OtherOf(above),
            leftOther = OtherOf(left);
        if (aboveOther == leftOther && aboveOther == modes.SecondOther)
            return 0;
        if (!above.HasTwo && !left.HasTwo)
        {
            if (
                aboveOther == modes.Fixed && leftOther == modes.FirstOther
                || leftOther == modes.Fixed && aboveOther == modes.FirstOther
            )
                return 4;
            return aboveOther == leftOther ? 3 : 1;
        }

        if (above.HasTwo && left.HasTwo)
            return aboveOther == leftOther ? 4 : 2;
        (int ofPair, int ofSingle) = above.HasTwo ? (aboveOther, leftOther) : (leftOther, aboveOther);
        if (ofPair == modes.SecondOther && ofSingle != modes.SecondOther)
            return 1;
        return ofSingle == modes.SecondOther && ofPair != modes.SecondOther ? 2 : 4;

        int OtherOf(in Vp9Block block) => block.HasTwo && !isFixedSecond ? block.Second : block.First;
    }

    private static bool Uses(in Vp9Block block, int reference) => block.First == reference || block.Second == reference;

    private static int LastContext(in Around around)
    {
        const int Last = 1;
        ref readonly Vp9Block above = ref around.Above,
            left = ref around.Left;
        if (!around.HasAbove && !around.HasLeft)
            return 2;
        if (!around.HasAbove || !around.HasLeft || above.IsWithin || left.IsWithin)
        {
            // Only one says something.
            ref readonly Vp9Block one = ref around.One;
            if (one.IsWithin)
                return 2;
            return one.HasTwo ? 1 + (Uses(one, Last) ? 1 : 0)
                : one.First == Last ? 4
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return 1 + (Uses(above, Last) || Uses(left, Last) ? 1 : 0);
        if (!above.HasTwo && !left.HasTwo)
            return (above.First == Last ? 2 : 0) + (left.First == Last ? 2 : 0);
        ref readonly Vp9Block pair = ref above.HasTwo ? ref above : ref left;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        return (single.First == Last ? 3 : 0) + (Uses(pair, Last) ? 1 : 0);
    }

    private static int GoldenContext(in Around around)
    {
        const int Last = 1,
            Golden = 2,
            Alternative = 3;
        ref readonly Vp9Block above = ref around.Above,
            left = ref around.Left;
        if (!around.HasAbove && !around.HasLeft)
            return 2;
        if (!around.HasAbove || !around.HasLeft)
        {
            ref readonly Vp9Block one = ref around.One;
            if (one.IsWithin || one.First == Last && !one.HasTwo)
                return 2;
            return !Uses(one, Golden) ? 0
                : one.HasTwo ? 3
                : 4;
        }

        if (above.IsWithin || left.IsWithin)
        {
            ref readonly Vp9Block one = ref around.One;
            if (one.IsWithin)
                return 2;
            if (one.HasTwo)
                return 1 + (Uses(one, Golden) ? 2 : 0);
            return one.First == Last ? 3
                : one.First == Golden ? 4
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return above.First == left.First && above.Second == left.Second
                ? Uses(above, Golden)
                    ? 3
                    : 0
                : 2;
        if (!above.HasTwo && !left.HasTwo)
        {
            if (above.First == Last && left.First == Last)
                return 3;
            if (above.First == Last || left.First == Last)
                return (above.First == Last ? left.First : above.First) == Golden ? 4 : 0;
            return (above.First == Golden ? 2 : 0) + (left.First == Golden ? 2 : 0);
        }

        ref readonly Vp9Block pair = ref above.HasTwo ? ref above : ref left;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        int has = Uses(pair, Golden) ? 1 : 0;
        return single.First switch
        {
            Golden => 3 + has,
            Alternative => has,
            _ => 1 + 2 * has,
        };
    }

    private void ReadVectors(ref Vp9Block block, in Around around, int row, int column)
    {
        Vp9Header header = frame.Header;
        int size = block.Size,
            context = 0;
        ReadOnlySpan<sbyte> looks = Looks.Slice(16 * size, 16);
        for (int i = 0; i < 2; i++)
        {
            if (!IsInside(row + looks[2 * i + 1], column + looks[2 * i]))
                continue;
            context += _grid.Blocks[_grid.Places[(row + looks[2 * i + 1]) * _grid.Columns + column + looks[2 * i]]].Mode switch
            {
                < Vp9Mode.Nearest => 9,
                Vp9Mode.Still => 3,
                Vp9Mode.New => 1,
                _ => 0,
            };
        }

        context = MovedContexts[context];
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
                FindVectors(block, row, column, i, mode == Vp9Mode.Near, -1, out Vector nearest, out Vector near);
                Vector vector = Coarser(mode == Vp9Mode.Near ? near : nearest);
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
                if (!IsOwnPart(size, part, out int same))
                {
                    (vectors[2 * part], vectors[2 * part + 1]) = (vectors[2 * same], vectors[2 * same + 1]);
                    continue;
                }

                mode = ReadMoved(context);
                if (mode == Vp9Mode.New && !hasBest)
                {
                    FindVectors(block, row, column, 0, false, -1, out firstBest, out _);
                    firstBest = Coarser(firstBest);
                    if (block.HasTwo)
                    {
                        FindVectors(block, row, column, 1, false, -1, out secondBest, out _);
                        secondBest = Coarser(secondBest);
                    }

                    hasBest = true;
                }

                for (int i = 0; i < pictures; i++)
                {
                    vectors[2 * part + i] = mode switch
                    {
                        Vp9Mode.New => ReadVector(i == 0 ? firstBest : secondBest),
                        Vp9Mode.Still => default,
                        _ => FindPart(block, row, column, i, mode == Vp9Mode.Near, part),
                    };
                }
            }
        }

        block.Mode = (byte)mode;
    }

    private bool IsInside(int row, int column) => row >= 0 && column >= _firstColumn && row < _grid.Rows && column < _endColumn;

    private int ReadMoved(int context)
    {
        int mode = Vp9Trees.Read(ref _bits, Vp9Trees.Moved, frame.Odds.All.AsSpan(Vp9Odds.MovedModes + 3 * context, 3));
        Counts.Others[Vp9Counts.MovedModes + 4 * context + mode]++;
        return Vp9Mode.Nearest + mode;
    }

    private int ReadFilter(in Around around)
    {
        int above = around.Above.Filter,
            left = around.Left.Filter;
        int context =
            left == above ? left
            : left == NoFilter ? above
            : above == NoFilter ? left
            : NoFilter;
        int filter = Vp9Trees.Read(ref _bits, Vp9Trees.Filters, frame.Odds.All.AsSpan(Vp9Odds.Filters + 2 * context, 2));
        Counts.Others[Vp9Counts.Filters + 3 * context + filter]++;
        return filter;
    }

    private static bool CanBeFine(Vector vector) => Math.Abs((int)vector.X) < 64 && Math.Abs((int)vector.Y) < 64;

    private Vector Coarser(Vector vector)
    {
        if (frame.Header.HasFinePrecision && CanBeFine(vector))
            return vector;
        return new Vector(Even(vector.X), Even(vector.Y));

        static short Even(short value) => (short)(value - (value & 1) * Math.Sign(value));
    }

    private Vector ReadVector(Vector near)
    {
        ReadOnlySpan<byte> odds = frame.Odds.All;
        bool isFine = frame.Header.HasFinePrecision && CanBeFine(near);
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

    // Finds the vector of a quarter of a block among those of the others and of the blocks around.
    private Vector FindPart(in Vp9Block block, int row, int column, int picture, bool isNear, int part)
    {
        if (part == 0)
        {
            FindVectors(block, row, column, picture, isNear, 0, out Vector first, out Vector second);
            return isNear ? second : first;
        }

        Vector same = block.Vectors[2 * (part == 3 ? 2 : 0) + picture];
        if (!isNear)
            return same;
        if (part == 3)
        {
            for (int other = 1; other >= 0; other--)
            {
                if (block.Vectors[2 * other + picture] != same)
                    return block.Vectors[2 * other + picture];
            }
        }

        FindVectors(block, row, column, picture, true, part, out Vector nearest, out Vector near);
        return nearest != same ? nearest
            : near != same ? near
            : default;
    }

    /// <summary>Finds two different vectors in the blocks around, and in the frame before.</summary>
    private void FindVectors(
        in Vp9Block block,
        int row,
        int column,
        int picture,
        bool needsBoth,
        int part,
        out Vector nearest,
        out Vector near
    )
    {
        var found = new Found(needsBoth);
        Search(ref found, block, row, column, picture == 0 ? block.First : block.Second, part);
        int size = block.Size;
        int width = Math.Max(1 << Vp9Sizes.Widths[size] >> 1, 1),
            height = Math.Max(1 << Vp9Sizes.Heights[size] >> 1, 1);
        (nearest, near) = (Clamp(found.First), Clamp(found.Second));

        Vector Clamp(Vector vector) =>
            new(
                Within(vector.X, -(column * 64) - Beyond, (_grid.Columns - width - column) * 64 + Beyond),
                Within(vector.Y, -(row * 64) - Beyond, (_grid.Rows - height - row) * 64 + Beyond)
            );

        static short Within(int value, int least, int most) => (short)Math.Clamp(value, least, most);
    }

    private void Search(ref Found found, in Vp9Block block, int row, int column, int reference, int part)
    {
        ReadOnlySpan<sbyte> looks = Looks.Slice(16 * block.Size, 16);
        Vp9Block[] blocks = _grid.Blocks;
        Span<int> places = stackalloc int[8];
        int count = 0;
        for (int i = 0; i < 8; i++)
        {
            int across = looks[2 * i];
            (int y, int x) = (row + looks[2 * i + 1], column + across);
            if (!IsInside(y, x))
                continue;
            int place = _grid.Places[y * _grid.Columns + x];
            places[count++] = place;
            ref readonly Vp9Block other = ref blocks[place];
            int which =
                other.First == reference ? 0
                : other.Second == reference ? 1
                : -1;
            if (which < 0)
                continue;
            int touching = part >= 0 && i < 2 ? Touching[2 * part + (across == 0 ? 1 : 0)] : 3;
            if (found.Add(other.Vectors[2 * touching + which]))
                return;
        }

        Vp9Grid.Trace former = default;
        if (frame.HasTraces)
        {
            former = _grid.FormerTraces[row * _grid.Columns + column];
            if (
                former.First == reference
                    ? found.Add(former.FirstVector)
                    : former.Second == reference && found.Add(former.SecondVector)
            )
                return;
        }

        bool isLater = frame.Header.IsLater[reference];
        foreach (int place in places[..count])
        {
            ref readonly Vp9Block other = ref blocks[place];
            if (AddOther(ref found, other.First, other.Second, other.FirstVector, other.SecondVector, reference, isLater))
                return;
        }

        if (frame.HasTraces)
            AddOther(ref found, former.First, former.Second, former.FirstVector, former.SecondVector, reference, isLater);
    }

    // Vectors into other pictures serve too, the other way round when those lie on the other side in time.
    private bool AddOther(
        ref Found found,
        int first,
        int second,
        Vector firstVector,
        Vector secondVector,
        int reference,
        bool isLater
    )
    {
        bool[] later = frame.Header.IsLater;
        if (first <= 0)
            return false;
        if (first != reference && found.Add(later[first] != isLater ? -firstVector : firstVector))
            return true;
        return second > 0
            && second != reference
            && secondVector != firstVector
            && found.Add(later[second] != isLater ? -secondVector : secondVector);
    }

    /// <summary>The vectors that were found: up to two different ones.</summary>
    private struct Found(bool needsBoth)
    {
        private bool _hasOne;

        internal Vector First { get; private set; }

        internal Vector Second { get; private set; }

        /// <summary>Adds one, and tells whether that is enough.</summary>
        internal bool Add(Vector vector)
        {
            if (!_hasOne)
            {
                (First, _hasOne) = (vector, true);
                return !needsBoth;
            }

            if (vector == First)
                return false;
            Second = vector;
            return true;
        }
    }
}
