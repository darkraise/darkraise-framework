namespace Darkraise.Video.H264;

/// <content>Tells the contexts of what is coded by arithmetic, which follow from what lies beside (ITU-T H.264, 9.3.3.1).</content>
internal abstract partial class H264BlockMaker
{
    // Kinds of blocks as the contexts count them (table 9-42); those of the colours of 4:4:4 come behind.
    private protected const int WholeFirst = 0;
    private protected const int WholeRest = 1;
    private protected const int Small = 2;
    private protected const int ColorFirst = 3;
    private protected const int ColorRest = 4;
    private protected const int Large = 5;

    // Where in the flags of a macroblock those stand that belong to no block.
    private protected const int FirstOfPlanes = 48;

    private protected const int KindsOfBlocks = 14;

    private protected int SkippedContext
    {
        get
        {
            return (_slice.Kind == H264SliceKind.B ? 24 : 11) + Told(Left) + Told(_above);

            int Told(int block) => block >= 0 && (_motion.Kinds[block] & H264BlockKind.Skipped) == 0 ? 1 : 0;
        }
    }

    private protected int LargeContext
    {
        get
        {
            return 399 + Told(Left) + Told(_above);

            int Told(int block) => block >= 0 && (_motion.Kinds[block] & H264BlockKind.Large) != 0 ? 1 : 0;
        }
    }

    private protected int ColorModeContext
    {
        get
        {
            return 64 + Told(Left) + Told(_above);

            // Inter macroblocks have none, and keep a mode of 0.
            int Told(int block) =>
                block >= 0 && (_motion.Kinds[block] & H264BlockKind.Intra) != 0 && _picture.ColorModes[block] != 0 ? 1 : 0;
        }
    }

    // How many macroblocks beside this one are there and are none of the kinds.
    private protected int CountOthers(H264BlockKind kinds)
    {
        int left = Left;
        return (left >= 0 && (_motion.Kinds[left] & kinds) == 0 ? 1 : 0)
            + (_above >= 0 && (_motion.Kinds[_above] & kinds) == 0 ? 1 : 0);
    }

    // That of whether a part comes from another reference than the first, by those to its left and above it.
    private protected int ReferenceContext(int list, int at) =>
        (_told[list][at - 1] ? 1 : 0) + (_told[list][at - CacheRow] ? 2 : 0);

    // That of whether a quarter has coefficients, by those of the quarters before it.
    private protected int PatternContext(int quarter, int before)
    {
        int x = quarter & 1,
            y = quarter >> 1,
            left = x == 1 ? before >> quarter - 1 & 1 : Told(_leftBlocks[y * 2]),
            above = y == 1 ? before >> quarter - 2 & 1 : Told(_above < 0 ? NotThere : _above * 16 + 12 + x * 2);
        return 73 + (1 - left) + 2 * (1 - above);

        // Where there is nothing, coefficients are expected.
        int Told(int block) => block < 0 ? 1 : _picture.Patterns[block >> 4] >> QuarterOf(block) & 1;
    }

    // Colours tell whether they have coefficients, and then whether they have more than the first ones.
    private protected int ColorPatternContext(bool isRest)
    {
        int left = Left < 0 ? 0 : _picture.Patterns[Left] >> 4,
            above = _above < 0 ? 0 : _picture.Patterns[_above] >> 4;
        return isRest ? 81 + (left == 2 ? 1 : 0) + (above == 2 ? 2 : 0) : 77 + (left != 0 ? 1 : 0) + (above != 0 ? 2 : 0);
    }

    // Where the contexts of a block's coefficients begin, by what it is (table 9-34 with 9-40): whether it has some, which ones
    // are there, which is the last, and how large they are.
    private static ReadOnlySpan<short> CodedContexts => [85, 89, 93, 97, 101, 1012, 460, 464, 468, 1016, 472, 476, 480, 1020];

    private protected static ReadOnlySpan<short> PlaceContexts =>
        [
            105,
            120,
            134,
            149,
            152,
            402,
            484,
            499,
            513,
            660,
            528,
            543,
            557,
            718,
            277,
            292,
            306,
            321,
            324,
            436,
            776,
            791,
            805,
            675,
            820,
            835,
            849,
            733,
        ];

    private protected static ReadOnlySpan<short> LastContexts =>
        [
            166,
            181,
            195,
            210,
            213,
            417,
            572,
            587,
            601,
            690,
            616,
            631,
            645,
            748,
            338,
            353,
            367,
            382,
            385,
            451,
            864,
            879,
            893,
            699,
            908,
            923,
            937,
            757,
        ];

    private protected static ReadOnlySpan<short> SizeContexts =>
        [227, 237, 247, 257, 266, 426, 952, 962, 972, 708, 982, 992, 1002, 766];

    // That of whether a block has coefficients (9.3.3.1.1.9).
    private protected int CodedContext(int kind, int plane, int x, int y, int first)
    {
        int left,
            above;
        if (first >= 0)
            (left, above) = (CodedOf(Left, first), CodedOf(_above, first));
        else
        {
            int at = plane * 16 + y * 4 + x;
            (int block, int place) = x > 0 ? (_block, at - 1) : LeftBlock(plane, y);
            left = CodedOf(block, x > 0 ? place : plane * 16 + place);
            above = y > 0 ? CodedOf(_block, at - 4) : CodedOf(_above, plane * 16 + LastRowOf(plane) * 4 + x);
        }

        return CodedContexts[kind] + left + 2 * above;

        int CodedOf(int block, int place)
        {
            if (block < 0)
                return (_kind & H264BlockKind.Intra) != 0 ? 1 : 0;
            // A block of 8 by 8 asks only others of that size.
            bool isOther = kind is 5 or 9 or 13 && (_motion.Kinds[block] & (H264BlockKind.Large | H264BlockKind.Plain)) == 0;
            return isOther ? 0 : (int)(_picture.Coded[block] >> place & 1);
        }
    }

    // The block to the left of one in the first column: its macroblock, and its place there.
    private protected (int Block, int Place) LeftBlock(int plane, int y)
    {
        bool isSmall = plane > 0 && _picture.Sequence.Chroma is 1 or 2,
            isHalfHigh = plane > 0 && _picture.Sequence.Chroma == 1;
        int left = _leftBlocks[isHalfHigh ? y * 2 : y];
        if (left < 0)
            return (NotThere, 0);
        int row = left >> 2 & 3;
        return (left >> 4, (isHalfHigh ? row >> 1 : row) * 4 + (isSmall ? 1 : 3));
    }

    private protected int LastRowOf(int plane) => plane > 0 && _picture.Sequence.Chroma == 1 ? 1 : 3;
}
