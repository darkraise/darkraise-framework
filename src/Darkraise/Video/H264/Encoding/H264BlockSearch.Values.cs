using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <content>Turns what is left of a macroblock into values, and these into coefficients.</content>
internal sealed partial class H264BlockSearch
{
    private const int ColorRow = 8,
        RestOfColors = 256,
        SizeOfColor = 64;

    // What is left of the brightness and of both colours, row by row.
    private readonly short[] _rest = new short[RestOfColors + 2 * SizeOfColor];
    private readonly float[] _turned = new float[256];
    private readonly Brightness _small = new();
    private readonly Brightness _large = new();

    /// <summary>The values of the brightness.</summary>
    private sealed class Brightness
    {
        internal short[] Levels { get; } = new short[256];

        internal int Pattern { get; set; }

        internal ushort Filled { get; set; }

        /// <summary>The squares of the errors, in those of steps.</summary>
        internal double Error { get; set; }

        /// <summary>These with what the values cost.</summary>
        internal double Weight { get; set; }
    }

    private Span<ushort> MadeOf(int plane) => _planes[plane].AsSpan(_starts[plane]);

    private ReadOnlySpan<ushort> SourceOf(int plane) => _shared.Source.Planes[plane].AsSpan(_starts[plane]);

    private void TakeRest(int plane)
    {
        int size = plane == 0 ? 16 : 8,
            stride = _strides[plane];
        Span<short> to = plane == 0 ? _rest : _rest.AsSpan(RestOfColors + (plane - 1) * SizeOfColor);
        SampleMatch.Subtract(SourceOf(plane), stride, MadeOf(plane), stride, to, size, size, size);
    }

    // Finds the values of the brightness with one of both transforms, after Keep.
    private void CodeBrightness(Brightness to, bool isLarge)
    {
        double price = _price / (_step * _step);
        float part = (float)(1 / _step);
        (to.Pattern, to.Filled, to.Error, to.Weight) = (0, 0, 0, 0);
        ref ulong coded = ref _picture.Coded[_block];
        coded = 0;
        for (int quarter = 0; quarter < 4; quarter++)
        {
            ulong before = coded;
            int blocks = isLarge ? 1 : 4,
                size = isLarge ? 64 : 16,
                bits = 0;
            double weight = 0,
                error = 0,
                empty = 0;
            for (int i = 0; i < blocks; i++)
            {
                int place = H264Blocks.Places[quarter * 4 + i],
                    x = place & 3,
                    y = place >> 2;
                ReadOnlySpan<short> rest = _rest.AsSpan(y * 4 * SourceRow + x * 4);
                Span<float> turned = _turned.AsSpan(0, size);
                Span<short> levels = to.Levels.AsSpan(quarter * 64 + i * 16, size);
                if (isLarge)
                    H264Quantiser.TurnLarge(rest, SourceRow, turned, part);
                else
                    H264Quantiser.TurnSmall(rest, SourceRow, turned, part);
                int kind = isLarge ? Large : Small;
                double own = _quantiser.Choose(turned, levels, kind, _contexts, price, out double energy, out double lost);
                double none = energy;
                empty += energy;
                if (!isLarge)
                {
                    int context = CodedContext(kind, 0, x, y, NotThere);
                    own += price * CostOf(context, 1);
                    none += price * CostOf(context, 0);
                }

                if (own < none)
                {
                    int own4 = (isLarge ? 0b110011 : 1) << place;
                    bits |= own4;
                    coded |= (uint)own4;
                    (weight, error) = (weight + own, error + lost);
                }
                else
                {
                    levels.Clear();
                    (weight, error) = (weight + none, error + energy);
                }
            }

            int told = PatternContext(quarter, to.Pattern);
            weight += price * CostOf(told, 1);
            double without = empty + price * CostOf(told, 0);
            if (bits == 0 || without <= weight)
            {
                to.Levels.AsSpan(quarter * 64, 64).Clear();
                coded = before;
                (weight, error) = (without, empty);
            }
            else
            {
                to.Pattern |= 1 << quarter;
                to.Filled |= (ushort)bits;
            }

            to.Weight += weight;
            to.Error += error;
        }
    }

    private static void PutBrightness(Brightness from, H264Macroblock to)
    {
        from.Levels.CopyTo(to.Levels, 0);
        to.Pattern = to.Pattern & ~15 | from.Pattern;
        to.Filled = from.Filled;
        to.Coded = to.Coded & ~0xFFFFUL | from.Filled;
    }

    // Finds the values of both colours, and gives the squares of the errors.
    private double CodeColors(H264Macroblock to, out double energy)
    {
        double square = _stepOfColors * _stepOfColors,
            price = _price / square;
        float part = (float)(1 / _stepOfColors);
        Span<float> firsts = stackalloc float[4];
        ref ulong coded = ref _picture.Coded[_block];
        coded &= 0xFFFF;
        double withRest = 0,
            withFirsts = 0,
            errorOfRest = 0,
            errorOfFirsts = 0,
            all = 0,
            allOfRest = 0;
        ulong ofFirsts = 0,
            ofRest = 0;
        for (int plane = 1; plane <= 2; plane++)
        {
            for (int i = 0; i < 4; i++)
            {
                int x = i & 1,
                    y = i >> 1,
                    at = RestOfColors + (plane - 1) * SizeOfColor + y * 4 * ColorRow + x * 4;
                Span<float> turned = _turned.AsSpan(0, 16);
                H264Quantiser.TurnSmall(_rest.AsSpan(at), ColorRow, turned, part);
                firsts[i] = turned[0];
                Span<short> levels = to.Levels.AsSpan(H264Macroblock.Colors + ((plane - 1) * 4 + i) * 16, 16);
                levels[0] = 0;
                int context = CodedContext(ColorRest, plane, x, y, NotThere);
                double own =
                        price * CostOf(context, 1)
                        + _quantiser.Choose(
                            turned[1..],
                            levels[1..],
                            ColorRest,
                            _contexts,
                            price,
                            out double rest,
                            out double lost
                        ),
                    none = rest + price * CostOf(context, 0);
                allOfRest += rest;
                if (own < none)
                {
                    ulong bit = 1UL << plane * 16 + y * 4 + x;
                    coded |= bit;
                    ofRest |= bit;
                    (withRest, errorOfRest) = (withRest + own, errorOfRest + lost);
                }
                else
                {
                    levels.Clear();
                    (withRest, errorOfRest) = (withRest + none, errorOfRest + rest);
                }
            }

            (float a, float b, float c, float d) = (firsts[0], firsts[1], firsts[2], firsts[3]);
            (firsts[0], firsts[1], firsts[2], firsts[3]) = (
                (a + b + c + d) / 2,
                (a - b + c - d) / 2,
                (a + b - c - d) / 2,
                (a - b - c + d) / 2
            );
            Span<short> first = to.Levels.AsSpan(H264Macroblock.ColorFirsts + (plane - 1) * 4, 4);
            int flag = CodedContext(ColorFirst, plane, 0, 0, FirstOfPlanes + plane);
            double some =
                    price * CostOf(flag, 1)
                    + _quantiser.Choose(firsts, first, ColorFirst, _contexts, price, out double left, out double lostOfFirst),
                nothing = left + price * CostOf(flag, 0);
            all += left;
            if (some < nothing)
            {
                ofFirsts |= 1UL << FirstOfPlanes + plane;
                (withFirsts, errorOfFirsts) = (withFirsts + some, errorOfFirsts + lostOfFirst);
            }
            else
            {
                first.Clear();
                (withFirsts, errorOfFirsts) = (withFirsts + nothing, errorOfFirsts + left);
            }
        }

        int isTold = ColorPatternContext(isRest: false),
            hasRest = ColorPatternContext(isRest: true);
        double none0 = all + allOfRest + price * CostOf(isTold, 0),
            one = withFirsts + allOfRest + price * (CostOf(isTold, 1) + CostOf(hasRest, 0)),
            two = withFirsts + withRest + price * (CostOf(isTold, 1) + CostOf(hasRest, 1));
        energy = (all + allOfRest) * square;
        int pattern =
            ofRest != 0 && two < one && two < none0 ? 2
            : ofFirsts != 0 && one < none0 ? 1
            : 0;
        if (pattern < 2)
        {
            to.Levels.AsSpan(H264Macroblock.Colors).Clear();
            ofRest = 0;
        }

        if (pattern == 0)
        {
            to.Levels.AsSpan(H264Macroblock.ColorFirsts, 8).Clear();
            ofFirsts = 0;
        }

        to.Pattern = to.Pattern & 15 | pattern << 4;
        to.Coded = to.Coded & (0xFFFF | 1UL << FirstOfPlanes) | ofFirsts | ofRest;
        return square
            * (
                pattern == 2 ? errorOfFirsts + errorOfRest
                : pattern == 1 ? errorOfFirsts + allOfRest
                : all + allOfRest
            );
    }

    // Puts the coefficients where they are added from, as they are when they were read.
    private void LoadCoefficients(H264Macroblock own)
    {
        _filled = 0;
        _isPlain = false;
        if (!own.HasValues)
            return;
        ReadOnlySpan<short> levels = own.Levels;
        ReadOnlySpan<byte> scan = H264Tables.ZigZag4;
        Span<int> firsts = stackalloc int[16];
        int quantizer = _quantizer,
            ofColors = _quantizerOfColors;
        int[] scales = _scales4[ListOf(0)];
        if ((own.Kind & H264BlockKind.Intra16) != 0)
        {
            for (int i = 0; i < 16; i++)
                firsts[scan[i]] = levels[H264Macroblock.Firsts + i];
            H264Transform.TurnFirst(firsts, scales[quantizer * 16]);
            for (int i = 0; i < 16; i++)
                SetFirst(0, i, firsts[H264Blocks.Places[i]]);
        }

        for (int part = 0; part < 4; part++)
        {
            if ((own.Pattern >> part & 1) == 0)
                continue;
            if (own.IsLarge)
            {
                int[] list = _scales8[own.IsIntra ? 0 : 1];
                ReadOnlySpan<byte> scan8 = H264Tables.ZigZag8;
                for (int i = 0; i < 64; i++)
                {
                    if (levels[part * 64 + i] is not 0 and short value)
                        _coefficients[part * 64 + scan8[i]] = value * list[quantizer * 64 + scan8[i]] + 32 >> 6;
                }

                _filled |= 1UL << part * 4;
                continue;
            }

            for (int i = part * 4; i < part * 4 + 4; i++)
                Set(0, i, own.Levels.AsSpan(i * 16, 16), scales, quantizer);
        }

        if (own.Pattern >> 4 == 0)
            return;
        for (int plane = 1; plane <= 2; plane++)
        {
            scales = _scales4[ListOf(plane)];
            for (int i = 0; i < 4; i++)
                firsts[i] = levels[H264Macroblock.ColorFirsts + (plane - 1) * 4 + i];
            H264Transform.TurnFour(firsts[..4], scales[ofColors * 16]);
            for (int i = 0; i < 4; i++)
            {
                SetFirst(plane, i, firsts[i]);
                Set(plane, i, own.Levels.AsSpan(H264Macroblock.Colors + ((plane - 1) * 4 + i) * 16, 16), scales, ofColors);
            }
        }

        void SetFirst(int plane, int block, int value)
        {
            if (value == 0)
                return;
            _coefficients[plane * 256 + block * 16] = value;
            _filled |= 1UL << plane * 16 + block;
        }

        void Set(int plane, int block, ReadOnlySpan<short> values, int[] scales, int quantizer)
        {
            if (!values.ContainsAnyExcept((short)0))
                return;
            ReadOnlySpan<byte> scan = H264Tables.ZigZag4;
            for (int i = 0; i < 16; i++)
            {
                if (values[i] != 0)
                    _coefficients[plane * 256 + block * 16 + scan[i]] = values[i] * scales[quantizer * 16 + scan[i]] + 8 >> 4;
            }

            _filled |= 1UL << plane * 16 + block;
        }
    }
}
