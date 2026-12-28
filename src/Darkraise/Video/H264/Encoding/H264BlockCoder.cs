namespace Darkraise.Video.H264.Encoding;

/// <summary>Tells a macroblock in the symbols of H.264 (ITU-T H.264, 7.3.5 and 9.3.2).</summary>
/// <remarks>The same code writes the symbols, tells what they would cost and learns from them, so that these never differ.</remarks>
internal abstract class H264BlockCoder : H264BlockMaker
{
    private const int Vertical = 47,
        Horizontal = 40;
    private const int DeltaContext = 60;

    /// <summary>Tells the macroblock on which this stands, and whether it is left out.</summary>
    private protected void CodeBlock<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        if (_slice.Kind != H264SliceKind.I)
            to.Add(SkippedContext, own.IsSkipped ? 1 : 0);
        Keep(own.Kind);
        _picture.Coded[_block] = own.Coded;
        if (own.IsSkipped)
            return;

        if (own.IsIntra)
            CodeIntra(ref to, own);
        else
        {
            CodeInterKind(ref to, own.Code);
            CodeMotion(ref to, own);
            CodePattern(ref to, own.Pattern);
            if ((own.Pattern & 15) != 0 && CanBeLarge(own))
                to.Add(LargeContext, own.IsLarge ? 1 : 0);
        }

        if (own.HasValues)
        {
            // All have the quantizer of the slice.
            to.Add(DeltaContext, 0);
            CodeValues(ref to, own);
        }
    }

    /// <summary>Whether no part of the macroblock is smaller than 8 by 8.</summary>
    private protected bool CanBeLarge(H264Macroblock own)
    {
        bool isP = _slice.Kind == H264SliceKind.P;
        return own.Code != (isP ? 3 : 22) || !own.PartCodes.AsSpan().ContainsAnyExceptInRange(0, isP ? 0 : 3);
    }

    private void CodeIntra<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        // One with its samples is told as a whole one, until that comes.
        bool isWhole = (own.Kind & (H264BlockKind.Intra16 | H264BlockKind.Plain)) != 0;
        int kind = isWhole ? own.Code : 0;
        switch (_slice.Kind)
        {
            case H264SliceKind.I:
                to.Add(3 + CountOthers(H264BlockKind.Intra4 | H264BlockKind.Intra8), isWhole ? 1 : 0);
                CodeWholeKind(ref to, kind, 5, 1);
                break;
            case H264SliceKind.P:
                to.Add(14, 1);
                to.Add(17, isWhole ? 1 : 0);
                CodeWholeKind(ref to, kind, 17, 0);
                break;
            default:
                to.Add(27 + CountOthers(H264BlockKind.Direct), 1);
                to.Add(30, 1);
                to.Add(31, 1);
                to.Add(32, 1);
                to.Add(32, 0);
                to.Add(32, 1);
                to.Add(32, isWhole ? 1 : 0);
                CodeWholeKind(ref to, kind, 32, 0);
                break;
        }

        if (own.IsPlain)
        {
            to.AddSamples(own.Levels.AsSpan(0, H264Macroblock.Samples));
            return;
        }

        if (!isWhole)
        {
            to.Add(LargeContext, own.IsLarge ? 1 : 0);
            for (int i = 0; i < 16; i += own.IsLarge ? 4 : 1)
                CodeMode(ref to, own.Modes, H264Blocks.Places[i]);
        }

        to.Add(ColorModeContext, own.ColorMode != 0 ? 1 : 0);
        if (own.ColorMode != 0)
        {
            to.Add(67, own.ColorMode > 1 ? 1 : 0);
            if (own.ColorMode > 1)
                to.Add(67, own.ColorMode - 2);
        }

        if (!isWhole)
            CodePattern(ref to, own.Pattern);
    }

    private static void CodeWholeKind<T>(ref T to, int kind, int context, int own)
        where T : struct, IH264Symbols
    {
        if (kind == 0)
            return;
        to.AddPlain(kind == H264Macroblock.PlainCode);
        if (kind == H264Macroblock.PlainCode)
            return;
        kind--;
        int colors = kind / 4 % 3;
        to.Add(context + 1, kind >= 12 ? 1 : 0);
        to.Add(context + 2, colors != 0 ? 1 : 0);
        if (colors != 0)
            to.Add(context + 2 + own, colors - 1);
        to.Add(context + 3 + own, kind >> 1 & 1);
        to.Add(context + 3 + 2 * own, kind & 1);
    }

    /// <summary>Tells how a block is predicted, when the ones before it are known.</summary>
    private protected void CodeMode<T>(ref T to, ReadOnlySpan<byte> modes, int place)
        where T : struct, IH264Symbols
    {
        int expected = ExpectedMode(modes, place),
            mode = modes[place];
        to.Add(68, mode == expected ? 1 : 0);
        if (mode == expected)
            return;
        int rest = mode < expected ? mode : mode - 1;
        for (int i = 0; i < 3; i++)
            to.Add(69, rest >> i & 1);
    }

    /// <summary>Tells the number of the kind of an inter macroblock (tables 9-36 and 9-37).</summary>
    private protected void CodeInterKind<T>(ref T to, int kind)
        where T : struct, IH264Symbols
    {
        if (_slice.Kind == H264SliceKind.P)
        {
            to.Add(14, 0);
            bool isHalf = kind is 1 or 2;
            to.Add(15, isHalf ? 1 : 0);
            to.Add(isHalf ? 17 : 16, kind is 1 or 3 ? 1 : 0);
            return;
        }

        to.Add(27 + CountOthers(H264BlockKind.Direct), kind != 0 ? 1 : 0);
        if (kind == 0)
            return;
        to.Add(30, kind > 2 ? 1 : 0);
        if (kind <= 2)
        {
            to.Add(32, kind - 1);
            return;
        }

        int code = kind switch
        {
            <= 10 => kind - 3,
            11 => 14,
            22 => 15,
            _ => kind + 4 >> 1,
        };
        to.Add(31, code >> 3);
        to.Add(32, code >> 2 & 1);
        to.Add(32, code >> 1 & 1);
        to.Add(32, code & 1);
        if (kind is > 11 and < 22)
            to.Add(32, kind & 1);
    }

    /// <summary>Tells the number of the kind of a quarter, of which those of B are whole.</summary>
    private protected void CodePartKind<T>(ref T to, int kind)
        where T : struct, IH264Symbols
    {
        if (_slice.Kind == H264SliceKind.P)
        {
            to.Add(21, kind == 0 ? 1 : 0);
            if (kind == 0)
                return;
            to.Add(22, kind > 1 ? 1 : 0);
            if (kind > 1)
                to.Add(23, 3 - kind);
            return;
        }

        to.Add(36, kind != 0 ? 1 : 0);
        if (kind == 0)
            return;
        to.Add(37, kind > 2 ? 1 : 0);
        if (kind > 2)
        {
            to.Add(38, 0);
            to.Add(39, 0);
        }

        to.Add(39, kind > 2 ? 0 : kind - 1);
    }

    /// <summary>Tells the motion of the macroblock, as it is read; afterwards the caches have it.</summary>
    private protected void CodeMotion<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        bool isB = _slice.Kind == H264SliceKind.B;
        LoadMotion();
        _picture.Directs[_block] = 0;
        if (isB && own.Code == 0)
        {
            _picture.Directs[_block] = 15;
            SetMotion(own);
        }
        else if (own.Code == (isB ? 22 : 3))
            CodeQuarters(ref to, own);
        else
            CodeHalves(ref to, own);
    }

    /// <summary>Puts the motion of a macroblock where samples are predicted from.</summary>
    private protected void SetMotion(H264Macroblock own)
    {
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
                SetQuarter(own, list, part);
        }
    }

    private void SetQuarter(H264Macroblock own, int list, int part)
    {
        int at = PlaceOfPart(part),
            from = (part >> 1) * 8 + (part & 1) * 2;
        for (int y = 0; y < 2; y++)
        {
            _indexes[list].AsSpan(at + y * CacheRow, 2).Fill(own.Indexes[list][part]);
            own.Vectors[list].AsSpan(from + y * 4, 2).CopyTo(_vectors[list].AsSpan(at + y * CacheRow));
        }
    }

    private protected static int PlaceOfPart(int part) => CacheStart + (part >> 1) * 2 * CacheRow + (part & 1) * 2;

    private void CodeHalves<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        // The quarters where the parts begin.
        int first = 0,
            second = ShapeOf(own.Code) == 1 ? 2 : 1,
            shape = ShapeOf(own.Code),
            parts = shape == 0 ? 1 : 2,
            width = shape == 2 ? 2 : 4,
            height = shape == 1 ? 2 : 4;
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < parts; part++)
            {
                int quarter = part == 0 ? first : second,
                    index = own.Indexes[list][quarter];
                if (index >= 0)
                    CodeReference(ref to, list, PlaceOfPart(quarter), index);
                Tell(list, PlaceOfPart(quarter), width, height, index);
            }
        }

        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < parts; part++)
            {
                int quarter = part == 0 ? first : second,
                    at = PlaceOfPart(quarter),
                    index = own.Indexes[list][quarter];
                Vector vector = default;
                if (index >= 0)
                {
                    Vector expected =
                        shape == 0 ? Expect(list, at, 4, index) : ExpectOfHalf(list, at, shape == 1, part == 1, index);
                    vector = own.Vectors[list][(quarter >> 1) * 8 + (quarter & 1) * 2];
                    CodeVector(ref to, list, at, width, height, expected, vector);
                }

                Place(list, at, width, height, index, vector);
            }
        }
    }

    /// <summary>How a macroblock is divided: 0 is whole, 1 in rows and 2 in columns.</summary>
    private protected int ShapeOf(int code) =>
        _slice.Kind == H264SliceKind.P ? code
        : code < 4 ? 0
        : code % 2 == 0 ? 1
        : 2;

    private void CodeQuarters<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        bool isB = _slice.Kind == H264SliceKind.B;
        int directs = 0;
        for (int part = 0; part < 4; part++)
        {
            CodePartKind(ref to, own.PartCodes[part]);
            if (isB && own.PartCodes[part] == 0)
                directs |= 1 << part;
        }

        _picture.Directs[_block] = (byte)directs;
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
            {
                int index = (directs >> part & 1) != 0 ? NotThere : own.Indexes[list][part];
                if (index >= 0)
                    CodeReference(ref to, list, PlaceOfPart(part), index);
                Tell(list, PlaceOfPart(part), 2, 2, index);
            }
        }

        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
            {
                int index = own.Indexes[list][part];
                if ((directs >> part & 1) != 0 || index < 0)
                {
                    SetQuarter(own, list, part);
                    continue;
                }

                int shape = isB ? 0 : own.PartCodes[part],
                    width = shape is 0 or 1 ? 2 : 1,
                    height = shape is 0 or 2 ? 2 : 1;
                for (int y = 0; y < 2; y += height)
                {
                    for (int x = 0; x < 2; x += width)
                    {
                        int at = PlaceOfPart(part) + y * CacheRow + x;
                        Vector vector = own.Vectors[list][((part >> 1) * 2 + y) * 4 + (part & 1) * 2 + x];
                        CodeVector(ref to, list, at, width, height, Expect(list, at, width, index), vector);
                        Place(list, at, width, height, index, vector);
                    }
                }
            }
        }
    }

    /// <summary>Tells a reference, by whether those to the left and above are others than the first.</summary>
    private protected void CodeReference<T>(ref T to, int list, int at, int index)
        where T : struct, IH264Symbols
    {
        if (_slice.References[list] == 1)
            return;
        int context = ReferenceContext(list, at);
        for (; index > 0; index--)
        {
            to.Add(54 + context, 1);
            context = (context >> 2) + 4;
        }

        to.Add(54 + context, 0);
    }

    private void CodeVector<T>(ref T to, int list, int at, int width, int height, Vector expected, Vector vector)
        where T : struct, IH264Symbols
    {
        const int Most = 255;
        ushort[] differences = _differences[list];
        int left = differences[at - 1],
            above = differences[at - CacheRow],
            across = (short)(vector.X - expected.X),
            down = (short)(vector.Y - expected.Y);
        CodeDifference(ref to, Horizontal, (left & 0xFF) + (above & 0xFF), across);
        CodeDifference(ref to, Vertical, (left >> 8) + (above >> 8), down);
        ushort kept = (ushort)(Math.Min(Math.Abs(across), Most) | Math.Min(Math.Abs(down), Most) << 8);
        for (int y = 0; y < height; y++)
            differences.AsSpan(at + y * CacheRow, width).Fill(kept);
    }

    /// <summary>Tells how far a vector is from what was expected along one axis.</summary>
    internal static void CodeDifference<T>(ref T to, int context, int beside, int value)
        where T : struct, IH264Symbols
    {
        const int MostUnary = 9;
        int size = Math.Abs(value);
        to.Add(
            context
                + (
                    beside < 3 ? 0
                    : beside > 32 ? 2
                    : 1
                ),
            size != 0 ? 1 : 0
        );
        if (size == 0)
            return;
        for (int told = 1; told < MostUnary; told++)
        {
            int next = Math.Min(told + 2, 6);
            to.Add(context + next, told < size ? 1 : 0);
            if (told >= size)
                break;
        }

        if (size >= MostUnary)
            CodeRest(ref to, size - MostUnary, 3);
        to.AddEven(value < 0 ? 1 : 0);
    }

    // A number whose code tells its length first (9.3.2.3).
    private static void CodeRest<T>(ref T to, int value, int bits)
        where T : struct, IH264Symbols
    {
        for (; value >= 1 << bits; bits++)
        {
            to.AddEven(1);
            value -= 1 << bits;
        }

        to.AddEven(0);
        while (--bits >= 0)
            to.AddEven(value >> bits & 1);
    }

    private protected void CodePattern<T>(ref T to, int pattern)
        where T : struct, IH264Symbols
    {
        for (int i = 0; i < 4; i++)
            to.Add(PatternContext(i, pattern & (1 << i) - 1), pattern >> i & 1);
        int colors = pattern >> 4;
        to.Add(ColorPatternContext(isRest: false), colors != 0 ? 1 : 0);
        if (colors != 0)
            to.Add(ColorPatternContext(isRest: true), colors - 1);
    }

    private void CodeValues<T>(ref T to, H264Macroblock own)
        where T : struct, IH264Symbols
    {
        ReadOnlySpan<short> levels = own.Levels;
        bool isWhole = (own.Kind & H264BlockKind.Intra16) != 0;
        if (isWhole)
            CodeToldValues(ref to, WholeFirst, 0, 0, 0, levels.Slice(H264Macroblock.Firsts, 16), FirstOfPlanes);
        for (int part = 0; part < 4; part++)
        {
            if ((own.Pattern >> part & 1) == 0)
                continue;
            if (own.IsLarge)
            {
                CodeLevels(ref to, Large, levels.Slice(part * 64, 64));
                continue;
            }

            for (int i = part * 4; i < part * 4 + 4; i++)
            {
                int place = H264Blocks.Places[i];
                // Without its first one a block has 15.
                ReadOnlySpan<short> block = levels.Slice(i * 16, 16);
                if (isWhole)
                    CodeToldValues(ref to, WholeRest, 0, place & 3, place >> 2, block[1..], NotThere);
                else
                    CodeToldValues(ref to, Small, 0, place & 3, place >> 2, block, NotThere);
            }
        }

        int colors = own.Pattern >> 4;
        for (int plane = 1; plane <= 2 && colors != 0; plane++)
        {
            ReadOnlySpan<short> firsts = levels.Slice(H264Macroblock.ColorFirsts + (plane - 1) * 4, 4);
            CodeToldValues(ref to, ColorFirst, plane, 0, 0, firsts, FirstOfPlanes + plane);
        }

        for (int i = 0; i < 8 && colors == 2; i++)
        {
            ReadOnlySpan<short> block = levels.Slice(H264Macroblock.Colors + i * 16, 16);
            CodeToldValues(ref to, ColorRest, 1 + (i >> 2), i & 1, i >> 1 & 1, block[1..], NotThere);
        }
    }

    // Tells whether a block has values, and then them.
    private void CodeToldValues<T>(ref T to, int kind, int plane, int x, int y, ReadOnlySpan<short> levels, int flag)
        where T : struct, IH264Symbols
    {
        bool isCoded = levels.ContainsAnyExcept((short)0);
        to.Add(CodedContext(kind, plane, x, y, flag), isCoded ? 1 : 0);
        if (isCoded)
            CodeLevels(ref to, kind, levels);
    }

    /// <summary>Tells the values of a block that has some.</summary>
    private static void CodeLevels<T>(ref T to, int kind, ReadOnlySpan<short> levels)
        where T : struct, IH264Symbols
    {
        const int MostUnary = 15;
        int place = PlaceContexts[kind],
            last = LastContexts[kind],
            size = SizeContexts[kind],
            end = levels.LastIndexOfAnyExcept((short)0);
        for (int i = 0; i <= end && i < levels.Length - 1; i++)
        {
            (int forPlace, int forLast) = PlacesOf(kind, i);
            to.Add(place + forPlace, levels[i] != 0 ? 1 : 0);
            if (levels[i] != 0)
                to.Add(last + forLast, i == end ? 1 : 0);
        }

        int ones = 0,
            larger = 0,
            most = kind == ColorFirst ? 3 : 4;
        for (int i = end; i >= 0; i--)
        {
            if (levels[i] == 0)
                continue;
            int value = Math.Abs((int)levels[i]);
            to.Add(size + (larger != 0 ? 0 : Math.Min(4, 1 + ones)), value > 1 ? 1 : 0);
            if (value == 1)
                ones++;
            else
            {
                int context = size + 5 + Math.Min(most, larger);
                for (int told = 2; told < MostUnary; told++)
                {
                    to.Add(context, told < value ? 1 : 0);
                    if (told >= value)
                        break;
                }

                if (value >= MostUnary)
                    CodeRest(ref to, value - MostUnary, 0);
                larger++;
            }

            to.AddEven(levels[i] < 0 ? 1 : 0);
        }
    }

    internal const int ColorFirstKind = ColorFirst;

    /// <summary>Tells where the contexts of a kind of blocks begin.</summary>
    internal static void ContextsOf(int kind, out int places, out int lasts, out int sizes) =>
        (places, lasts, sizes) = (PlaceContexts[kind], LastContexts[kind], SizeContexts[kind]);

    /// <summary>Which contexts a value has: for whether it is there, and for whether it is the last.</summary>
    internal static (int Place, int Last) PlacesOf(int kind, int i) =>
        kind switch
        {
            Large => (H264Tables.SignificantFrame8[i], H264Tables.Last8[i]),
            ColorFirst => (Math.Min(i, 2), Math.Min(i, 2)),
            _ => (i, i),
        };
}
