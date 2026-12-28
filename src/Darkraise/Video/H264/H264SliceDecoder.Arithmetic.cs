using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Reads what is coded by arithmetic, where the context follows from what lies beside (ITU-T H.264, 9.3.2 and 9.3.3).</content>
internal sealed partial class H264SliceDecoder
{
    private bool ReadSkipped()
    {
        int context = _slice.Kind == H264SliceKind.B ? 24 : 11;
        return _arithmetic.Decode(context + Told(Left) + Told(_above)) != 0;

        int Told(int block) => block >= 0 && (_motion.Kinds[block] & H264BlockKind.Skipped) == 0 ? 1 : 0;
    }

    private bool ReadField()
    {
        (int left, int above) = PairsBeside();
        return _arithmetic.Decode(70 + (left >= 0 && IsOfField(left) ? 1 : 0) + (above >= 0 && IsOfField(above) ? 1 : 0)) != 0;
    }

    private bool ReadLargeArithmetic()
    {
        return _arithmetic.Decode(399 + Told(Left) + Told(_above)) != 0;

        int Told(int block) => block >= 0 && (_motion.Kinds[block] & H264BlockKind.Large) != 0 ? 1 : 0;
    }

    private int ReadKindArithmetic(out bool isIntra)
    {
        isIntra = true;
        switch (_slice.Kind)
        {
            case H264SliceKind.I:
                int beside = CountOthers(H264BlockKind.Intra4 | H264BlockKind.Intra8);
                return _arithmetic.Decode(3 + beside) == 0 ? 0 : ReadWholeKind(5, 1);
            case H264SliceKind.P:
                if (_arithmetic.Decode(14) != 0)
                    return ReadIntraKind(17);
                isIntra = false;
                return _arithmetic.Decode(15) == 0 ? 3 * _arithmetic.Decode(16) : 2 - _arithmetic.Decode(17);
            default:
                int kind = ReadKindOfB();
                isIntra = kind < 0;
                return isIntra ? ReadIntraKind(32) : kind;
        }
    }

    // How many macroblocks beside this one are there and are none of the kinds.
    private int CountOthers(H264BlockKind kinds)
    {
        int left = Left;
        return (left >= 0 && (_motion.Kinds[left] & kinds) == 0 ? 1 : 0)
            + (_above >= 0 && (_motion.Kinds[_above] & kinds) == 0 ? 1 : 0);
    }

    private int ReadIntraKind(int context) => _arithmetic.Decode(context) == 0 ? 0 : ReadWholeKind(context, 0);

    // In intra slices the later values have contexts of their own.
    private int ReadWholeKind(int context, int own)
    {
        if (_arithmetic.DecodeEnd())
            return PlainKind;
        int kind = 1 + 12 * _arithmetic.Decode(context + 1);
        if (_arithmetic.Decode(context + 2) != 0)
            kind += 4 + 4 * _arithmetic.Decode(context + 2 + own);
        kind += 2 * _arithmetic.Decode(context + 3 + own);
        return kind + _arithmetic.Decode(context + 3 + 2 * own);
    }

    // Gives -1 for an intra macroblock (table 9-37).
    private int ReadKindOfB()
    {
        if (_arithmetic.Decode(27 + CountOthers(H264BlockKind.Direct)) == 0)
            return 0;
        if (_arithmetic.Decode(30) == 0)
            return 1 + _arithmetic.Decode(32);
        int code = _arithmetic.Decode(31) << 3;
        code |= _arithmetic.Decode(32) << 2;
        code |= _arithmetic.Decode(32) << 1;
        code |= _arithmetic.Decode(32);
        return code switch
        {
            < 8 => code + 3,
            13 => -1,
            14 => 11,
            15 => 22,
            _ => (code << 1 | _arithmetic.Decode(32)) - 4,
        };
    }

    private int ReadPartKindArithmetic()
    {
        if (_slice.Kind == H264SliceKind.P)
        {
            return _arithmetic.Decode(21) != 0 ? 0
                : _arithmetic.Decode(22) == 0 ? 1
                : 3 - _arithmetic.Decode(23);
        }

        if (_arithmetic.Decode(36) == 0)
            return 0;
        if (_arithmetic.Decode(37) == 0)
            return 1 + _arithmetic.Decode(39);
        int kind = 3;
        if (_arithmetic.Decode(38) != 0)
        {
            if (_arithmetic.Decode(39) != 0)
                return 11 + _arithmetic.Decode(39);
            kind += 4;
        }

        kind += 2 * _arithmetic.Decode(39);
        return kind + _arithmetic.Decode(39);
    }

    private int ReadDeltaArithmetic()
    {
        const int Most = 200;
        int context = 60 + (_lastDelta != 0 ? 1 : 0),
            value = 0;
        while (_arithmetic.Decode(context) != 0)
        {
            context = value == 0 ? 62 : 63;
            if (++value > Most)
                throw new MalformedFileException("The quantizer of a macroblock of H.264 is out of its range.");
        }

        return (value & 1) != 0 ? (value + 1) / 2 : -value / 2;
    }

    private int ReadColorModeArithmetic()
    {
        int context = 64 + Told(Left) + Told(_above);
        return _arithmetic.Decode(context) == 0 ? 0
            : _arithmetic.Decode(67) == 0 ? 1
            : 2 + _arithmetic.Decode(67);

        // Inter macroblocks have none, and keep a mode of 0.
        int Told(int block) =>
            block >= 0 && (_motion.Kinds[block] & H264BlockKind.Intra) != 0 && _picture.ColorModes[block] != 0 ? 1 : 0;
    }

    private int ReadPatternArithmetic()
    {
        int luma = 0;
        for (int i = 0; i < 4; i++)
        {
            int x = i & 1,
                y = i >> 1,
                left = x == 1 ? luma >> i - 1 & 1 : QuarterOf(_leftBlocks[y * 2]),
                above = y == 1 ? luma >> i - 2 & 1 : QuarterOf(_above < 0 ? NotThere : _above * 16 + 12 + x * 2);
            luma |= _arithmetic.Decode(73 + (1 - left) + 2 * (1 - above)) << i;
        }

        if (_picture.Sequence.Chroma is not (1 or 2))
            return luma;
        int besideLeft = Left < 0 ? 0 : _picture.Patterns[Left] >> 4,
            besideAbove = _above < 0 ? 0 : _picture.Patterns[_above] >> 4;
        if (_arithmetic.Decode(77 + (besideLeft != 0 ? 1 : 0) + (besideAbove != 0 ? 2 : 0)) == 0)
            return luma;
        int more = _arithmetic.Decode(81 + (besideLeft == 2 ? 1 : 0) + (besideAbove == 2 ? 2 : 0));
        return luma | 1 + more << 4;

        // Where there is nothing, coefficients are expected.
        int QuarterOf(int block)
        {
            if (block < 0)
                return 1;
            int place = block & 15,
                quarter = (place >> 3) * 2 + (place >> 1 & 1);
            return _picture.Patterns[block >> 4] >> quarter & 1;
        }
    }

    private int ReadReferenceArithmetic(int list, int at)
    {
        const int Most = 32;
        int context = (_told[list][at - 1] ? 1 : 0) + (_told[list][at - CacheRow] ? 2 : 0),
            index = 0;
        while (_arithmetic.Decode(54 + context) != 0)
        {
            context = (context >> 2) + 4;
            if (++index >= Most)
                throw new MalformedFileException("A macroblock of H.264 names a reference that cannot be.");
        }

        return index;
    }

    private int ReadDifferenceArithmetic(int context, int beside)
    {
        const int MostUnary = 9,
            MostBits = 24;
        if (
            _arithmetic.Decode(
                context
                    + (
                        beside < 3 ? 0
                        : beside > 32 ? 2
                        : 1
                    )
            ) == 0
        )
            return 0;
        int value = 1;
        for (int next = 3; value < MostUnary && _arithmetic.Decode(context + next) != 0; next = Math.Min(next + 1, 6))
            value++;
        if (value == MostUnary)
            value += ReadRest(3, MostBits);
        return _arithmetic.DecodeEven() != 0 ? -value : value;
    }

    // A number whose code tells its length first (9.3.2.3).
    private int ReadRest(int bits, int most)
    {
        int value = 0;
        while (_arithmetic.DecodeEven() != 0)
        {
            value += 1 << bits;
            if (++bits > most)
                throw new MalformedFileException("A number of H.264 is too long.");
        }

        while (--bits >= 0)
            value += _arithmetic.DecodeEven() << bits;
        return value;
    }

    // Where the contexts of a block's coefficients begin, by what it is (table 9-34 with 9-40): whether it has some, which ones
    // are there, which is the last, and how large they are.
    private static ReadOnlySpan<short> CodedContexts => [85, 89, 93, 97, 101, 1012, 460, 464, 468, 1016, 472, 476, 480, 1020];

    private static ReadOnlySpan<short> PlaceContexts =>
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

    private static ReadOnlySpan<short> LastContexts =>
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

    private static ReadOnlySpan<short> SizeContexts => [227, 237, 247, 257, 266, 426, 952, 962, 972, 708, 982, 992, 1002, 766];

    private const int KindsOfBlocks = 14;

    /// <summary>
    /// Reads the coefficients of a block, whose places and values it gives in the order of the stream from the last to the first.
    /// </summary>
    private int ReadCoefficientsArithmetic(int kind, int count, Span<int> places, Span<int> values)
    {
        const int OfColorsFirst = 3,
            MostUnary = 14,
            MostBits = 24;
        int field = _isField ? KindsOfBlocks : 0,
            place = PlaceContexts[field + kind],
            last = LastContexts[field + kind],
            size = SizeContexts[kind],
            found = 0;
        bool isLarge = kind is 5 or 9 or 13;
        ReadOnlySpan<byte> ofPlaces = _isField ? H264Tables.SignificantField8 : H264Tables.SignificantFrame8,
            ofLasts = H264Tables.Last8;
        // Of the first ones of colours as many share a context as there are blocks of a colour in a quarter.
        int shared = count >> 2,
            i = 0;
        for (; i < count - 1; i++)
        {
            int forPlace,
                forLast;
            if (isLarge)
                (forPlace, forLast) = (ofPlaces[i], ofLasts[i]);
            else if (kind == OfColorsFirst)
                forPlace = forLast = Math.Min(i / shared, 2);
            else
                forPlace = forLast = i;
            if (_arithmetic.Decode(place + forPlace) == 0)
                continue;
            places[found++] = i;
            if (_arithmetic.Decode(last + forLast) != 0)
                break;
        }

        if (i == count - 1)
            places[found++] = i;
        places[..found].Reverse();
        int ones = 0,
            larger = 0,
            most = kind == OfColorsFirst ? 3 : 4;
        for (int n = 0; n < found; n++)
        {
            int value = 1;
            if (_arithmetic.Decode(size + (larger != 0 ? 0 : Math.Min(4, 1 + ones))) == 0)
                ones++;
            else
            {
                int context = size + 5 + Math.Min(most, larger);
                value = 2;
                while (value <= MostUnary && _arithmetic.Decode(context) != 0)
                    value++;
                if (value > MostUnary)
                    value += ReadRest(0, MostBits);
                larger++;
            }

            values[n] = _arithmetic.DecodeEven() != 0 ? -value : value;
        }

        return found;
    }

    // Whether a block says that it has coefficients (9.3.3.1.1.9).
    private bool ReadCoded(int kind, int plane, int x, int y, int first)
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

        return _arithmetic.Decode(CodedContexts[kind] + left + 2 * above) != 0;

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
    private (int Block, int Place) LeftBlock(int plane, int y)
    {
        bool isSmall = plane > 0 && _picture.Sequence.Chroma is 1 or 2,
            isHalfHigh = plane > 0 && _picture.Sequence.Chroma == 1;
        int left = _leftBlocks[isHalfHigh ? y * 2 : y];
        if (left < 0)
            return (NotThere, 0);
        int row = left >> 2 & 3;
        return (left >> 4, (isHalfHigh ? row >> 1 : row) * 4 + (isSmall ? 1 : 3));
    }

    private int LastRowOf(int plane) => plane > 0 && _picture.Sequence.Chroma == 1 ? 1 : 3;
}
