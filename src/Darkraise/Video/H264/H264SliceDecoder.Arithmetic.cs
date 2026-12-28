using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Reads what is coded by arithmetic, where the context follows from what lies beside (ITU-T H.264, 9.3.2 and 9.3.3).</content>
internal sealed partial class H264SliceDecoder
{
    private bool ReadSkipped()
    {
        return _arithmetic.Decode(SkippedContext) != 0;
    }

    private bool ReadField()
    {
        (int left, int above) = PairsBeside();
        return _arithmetic.Decode(70 + (left >= 0 && IsOfField(left) ? 1 : 0) + (above >= 0 && IsOfField(above) ? 1 : 0)) != 0;
    }

    private bool ReadLargeArithmetic()
    {
        return _arithmetic.Decode(LargeContext) != 0;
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
        return _arithmetic.Decode(ColorModeContext) == 0 ? 0
            : _arithmetic.Decode(67) == 0 ? 1
            : 2 + _arithmetic.Decode(67);
    }

    private int ReadPatternArithmetic()
    {
        int luma = 0;
        for (int i = 0; i < 4; i++)
            luma |= _arithmetic.Decode(PatternContext(i, luma)) << i;
        if (_picture.Sequence.Chroma is not (1 or 2) || _arithmetic.Decode(ColorPatternContext(isRest: false)) == 0)
            return luma;
        return luma | 1 + _arithmetic.Decode(ColorPatternContext(isRest: true)) << 4;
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

    // Whether a block says that it has coefficients.
    private bool ReadCoded(int kind, int plane, int x, int y, int first) =>
        _arithmetic.Decode(CodedContext(kind, plane, x, y, first)) != 0;
}
