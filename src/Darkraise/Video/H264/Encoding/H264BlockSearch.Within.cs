using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <content>Finds how a macroblock is made best from the samples around it.</content>
internal sealed partial class H264BlockSearch
{
    private const int Modes = 9,
        Slope = 3;

    private readonly (int Mode, double Estimate)[] _modes = new (int, double)[Modes];
    private readonly short[] _bestLevels = new short[64];
    private readonly short[] _triedLevels = new short[64];
    private readonly short[] _blockRest = new short[64];
    private readonly H264Macroblock _colors = new();

    // Tries it all, unless other pictures give what is much better.
    private void SearchWithin(double moved)
    {
        LocateEdges();
        double whole = double.MaxValue;
        int wholeMode = 0;
        ReadOnlySpan<int> usual = [0, 1, 2, 3];
        foreach (int mode in usual)
        {
            if (!IsWholeAllowed(mode))
                continue;
            PredictWhole(0, mode);
            double estimate = Compare(0, 0, 0, 16) + _patternPrice * H264SymbolCosts.Bit * 2;
            if (estimate < whole)
                (whole, wholeMode) = (estimate, mode);
        }

        if (whole > _depth.WithinLimit * moved)
            return;
        Keep(H264BlockKind.Intra4);
        double colorError = SearchColors();
        TryWhole(wholeMode, colorError);
        TryBlocks(isLarge: true, colorError);
        TryBlocks(isLarge: false, colorError);
    }

    private bool IsWholeAllowed(int mode) =>
        mode switch
        {
            0 => AroundAll.HasAbove,
            1 => AroundAll.HasLeft,
            Slope => AroundAll is { HasAbove: true, HasLeft: true, HasCorner: true },
            _ => true,
        };

    // Tells how far a square of what was made is from the source.
    private int Compare(int plane, int x, int y, int size)
    {
        int stride = _strides[plane],
            at = y * stride + x;
        return SampleMatch.Patterns(SourceOf(plane)[at..], stride, MadeOf(plane)[at..], stride, size, size);
    }

    private double SearchColors()
    {
        double least = double.MaxValue;
        int best = 0;
        for (int mode = 0; mode < 4; mode++)
        {
            // The colours name the modes in another order.
            int name = mode switch
            {
                0 => DcMode,
                1 => 1,
                2 => 0,
                _ => Slope,
            };
            if (!IsWholeAllowed(name))
                continue;
            PredictColor(1, mode);
            PredictColor(2, mode);
            double estimate = Compare(1, 0, 0, 8) + Compare(2, 0, 0, 8) + _patternPrice * CostOfColorMode(mode);
            if (estimate < least)
                (least, best) = (estimate, mode);
        }

        PredictColor(1, best);
        PredictColor(2, best);
        TakeRest(1);
        TakeRest(2);
        _colors.ClearLevels();
        _colors.ColorMode = best;
        return CodeColors(_colors, out _);
    }

    private int CostOfColorMode(int mode)
    {
        int first = CostOf(ColorModeContext, mode != 0 ? 1 : 0);
        return mode == 0 ? first
            : mode == 1 ? first + CostOf(67, 0)
            : first + CostOf(67, 1) + CostOf(67, mode - 2);
    }

    // Tries a mode for the whole macroblock, whose first coefficients are turned once more.
    private void TryWhole(int mode, double colorError)
    {
        H264Macroblock own = _tried;
        own.ClearLevels();
        own.Kind = H264BlockKind.Intra16;
        own.Modes.AsSpan().Fill(DcMode);
        Keep(own.Kind);
        PredictWhole(0, mode);
        TakeRest(0);
        double price = _price / (_step * _step),
            weight = 0,
            error = 0,
            empty = 0;
        float part = (float)(1 / _step);
        Span<float> firsts = stackalloc float[16];
        ref ulong coded = ref _picture.Coded[_block];
        coded = 0;
        for (int i = 0; i < 16; i++)
        {
            int place = H264Blocks.Places[i],
                x = place & 3,
                y = place >> 2;
            Span<float> turned = _turned.AsSpan(0, 16);
            H264Quantiser.TurnSmall(_rest.AsSpan(y * 4 * SourceRow + x * 4), SourceRow, turned, part);
            firsts[place] = turned[0];
            Span<short> levels = own.Levels.AsSpan(i * 16 + 1, 15);
            int context = CodedContext(WholeRest, 0, x, y, NotThere);
            double some =
                    price * CostOf(context, 1)
                    + _quantiser.Choose(turned[1..], levels, WholeRest, _contexts, price, out double energy, out double lost),
                none = energy + price * CostOf(context, 0);
            empty += energy;
            if (some < none)
            {
                coded |= 1UL << place;
                (weight, error) = (weight + some, error + lost);
            }
            else
            {
                levels.Clear();
                (weight, error) = (weight + none, error + energy);
            }
        }

        if (coded == 0 || empty <= weight)
        {
            own.Levels.AsSpan(0, 256).Clear();
            (coded, error) = (0, empty);
        }
        else
            own.Pattern = 15;
        own.Coded = coded;
        own.Filled = (ushort)coded;

        TurnFirsts(firsts);
        Span<float> ordered = stackalloc float[16];
        ReadOnlySpan<byte> scan = H264Tables.ZigZag4;
        for (int i = 0; i < 16; i++)
            ordered[i] = firsts[scan[i]];
        Span<short> first = own.Levels.AsSpan(H264Macroblock.Firsts, 16);
        int flag = CodedContext(WholeFirst, 0, 0, 0, FirstOfPlanes);
        double with =
            price * CostOf(flag, 1)
            + _quantiser.Choose(ordered, first, WholeFirst, _contexts, price, out double left, out double lostOfFirsts);
        if (with < left + price * CostOf(flag, 0))
        {
            own.Coded |= 1UL << FirstOfPlanes;
            error += lostOfFirsts;
        }
        else
        {
            first.Clear();
            error += left;
        }

        own.CopyColors(_colors);
        own.Code = 1 + mode + 4 * (own.Pattern >> 4) + (own.Pattern & 15) / 15 * 12;
        Weigh(error * _step * _step + colorError);
    }

    // The patterns of the first coefficients, of length 1 (8.5.10).
    private static void TurnFirsts(Span<float> values)
    {
        for (int i = 0; i < 4; i++)
            Turn(values[(4 * i)..], 1);
        for (int i = 0; i < 4; i++)
            Turn(values[i..], 4);

        static void Turn(Span<float> v, int step)
        {
            (float a, float b, float c, float d) = (v[0], v[step], v[2 * step], v[3 * step]);
            v[0] = (a + b + c + d) / 2;
            v[step] = (a + b - c - d) / 2;
            v[2 * step] = (a - b - c + d) / 2;
            v[3 * step] = (a - b + c - d) / 2;
        }
    }

    // Finds a mode for each block of 4 by 4 or 8 by 8, one after the other, because each is made from those before.
    private void TryBlocks(bool isLarge, double colorError)
    {
        H264Macroblock own = _tried;
        own.ClearLevels();
        own.Kind = isLarge ? H264BlockKind.Intra8 | H264BlockKind.Large : H264BlockKind.Intra4;
        own.Code = 0;
        Keep(own.Kind);
        ref ulong coded = ref _picture.Coded[_block];
        coded = 0;
        double weight = 0,
            error = 0,
            square = _step * _step;
        int step = isLarge ? 4 : 1,
            bits = 0;
        for (int i = 0; i < 16; i += step)
        {
            weight += TryBlock(own, i, isLarge, out double lost) * square;
            error += lost * square;
            if (weight + colorError > _least)
                return;
            int place = H264Blocks.Places[i];
            if ((coded >> place & 1) != 0)
                bits |= 1 << (i >> 2);
        }

        own.Pattern = bits;
        own.Filled = (ushort)coded;
        own.Coded = coded & 0xFFFF;
        own.CopyColors(_colors);
        Weigh(error + colorError);
    }

    private double TryBlock(H264Macroblock own, int number, bool isLarge, out double error)
    {
        int place = H264Blocks.Places[number],
            x = place & 3,
            y = place >> 2,
            size = isLarge ? 8 : 4,
            count = 0,
            stride = _strides[0];
        Span<ushort> edge = stackalloc ushort[3 * EdgeSize];
        Edges around = isLarge ? ReadLargeEdge(edge, 0, number >> 2, out int at) : ReadSmallEdge(edge, 0, place, out at);
        Blend(edge, size);
        int expected = ExpectedMode(own.Modes, place),
            usual = CostOf(68, 1),
            other = CostOf(68, 0) + 3 * H264SymbolCosts.Bit;
        for (int mode = 0; mode < Modes; mode++)
        {
            if (!around.Allow(mode))
                continue;
            Predict(edge, 0, at, size, mode, around);
            _modes[count++] = (mode, Compare(0, x * 4, y * 4, size) + _patternPrice * (mode == expected ? usual : other));
        }

        double price = _price / (_step * _step),
            least = double.MaxValue;
        float part = (float)(1 / _step);
        int best = DcMode,
            values = size * size,
            kind = isLarge ? Large : Small,
            context = isLarge ? 0 : CodedContext(kind, 0, x, y, NotThere);
        bool isCoded = false;
        error = 0;
        for (int i = 0; i < Math.Min(_depth.Within, count); i++)
        {
            int next = i;
            for (int k = i + 1; k < count; k++)
            {
                if (_modes[k].Estimate < _modes[next].Estimate)
                    next = k;
            }

            (_modes[i], _modes[next]) = (_modes[next], _modes[i]);
            int mode = _modes[i].Mode;
            Predict(edge, 0, at, size, mode, around);
            SampleMatch.Subtract(
                _shared.Source.Planes[0].AsSpan(at),
                stride,
                _planes[0].AsSpan(at),
                stride,
                _blockRest,
                size,
                size,
                size
            );
            Span<float> turned = _turned.AsSpan(0, values);
            if (isLarge)
                H264Quantiser.TurnLarge(_blockRest, size, turned, part);
            else
                H264Quantiser.TurnSmall(_blockRest, size, turned, part);
            Span<short> levels = _triedLevels.AsSpan(0, values);
            double some = _quantiser.Choose(turned, levels, kind, _contexts, price, out double none, out double lost),
                energy = none;
            if (!isLarge)
            {
                some += price * CostOf(context, 1);
                none += price * CostOf(context, 0);
            }

            bool hasSome = some < none;
            double weight = Math.Min(some, none) + price * (mode == expected ? usual : other);
            if (weight >= least)
                continue;
            (least, best, isCoded, error) = (weight, mode, hasSome, hasSome ? lost : energy);
            if (hasSome)
                levels.CopyTo(_bestLevels);
            else
                _bestLevels.AsSpan(0, values).Clear();
        }

        own.Modes[place] = (byte)best;
        if (isLarge)
            (own.Modes[place + 1], own.Modes[place + 4], own.Modes[place + 5]) = ((byte)best, (byte)best, (byte)best);
        Predict(edge, 0, at, size, best, around);
        if (!isCoded)
            return least;
        _bestLevels.AsSpan(0, values).CopyTo(own.Levels.AsSpan(number * 16));
        _picture.Coded[_block] |= (isLarge ? 0b110011UL : 1) << place;
        AddBlock(number, at, size, best);
        return least;
    }

    private void AddBlock(int number, int at, int size, int mode)
    {
        ReadOnlySpan<short> levels = _bestLevels;
        if (size == 8)
        {
            ReadOnlySpan<int> scales = _scales8[0].AsSpan(_quantizer * 64, 64);
            ReadOnlySpan<byte> scan = H264Tables.ZigZag8;
            for (int i = 0; i < 64; i++)
                _coefficients[number * 16 + scan[i]] = levels[i] * scales[scan[i]] + 32 >> 6;
        }
        else
        {
            ReadOnlySpan<int> scales = _scales4[0].AsSpan(_quantizer * 16, 16);
            ReadOnlySpan<byte> scan = H264Tables.ZigZag4;
            for (int i = 0; i < 16; i++)
                _coefficients[number * 16 + scan[i]] = levels[i] * scales[scan[i]] + 8 >> 4;
        }

        _filled = 1UL << number;
        _isPlain = false;
        Add(0, number, at, size, mode, begins: true);
    }
}
