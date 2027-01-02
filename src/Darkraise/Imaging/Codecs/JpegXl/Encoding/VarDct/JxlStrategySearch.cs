// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ac_strategy.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// AcStrategyHeuristics: the transforms of a tile, chosen by an estimate of the bits and of the visible loss of each. The
// best 8x8 transform of every block comes first, then merges to larger ones, up to 64x64. One instance per thread.
internal sealed class JxlStrategySearch
{
    private const int TileDim = JxlColorCorrelation.TileDimInBlocks;
    private const int MaxArea = 64 * 64;

    private const float Mul16X8 = (float)1.25;
    private const float Mul16X16 = (float)1.35;
    private const float Mul16X32 = (float)1.5;
    private const float Mul32X32 = (float)1.5;
    private const float Mul64X32 = (float)2.26;
    private const float Mul64X64 = (float)2.26;

    // The 8x8 transforms, the highest speed tier that tries each, and the factor on its bits.
    private static readonly (JxlAcStrategyType Type, int MaxTier, double Factor)[] Transforms8X8 =
    [
        (JxlAcStrategyType.Dct, 9, 0.8),
        (JxlAcStrategyType.Dct4X4, 5, 1.08),
        (JxlAcStrategyType.Dct2X2, 5, 0.95),
        (JxlAcStrategyType.Dct4X8, 4, 0.85931637428340035),
        (JxlAcStrategyType.Dct8X4, 4, 0.85931637428340035),
        (JxlAcStrategyType.Identity, 5, 1.0427542510634957),
        (JxlAcStrategyType.Afv0, 4, 0.81779489591359944),
        (JxlAcStrategyType.Afv1, 4, 0.81779489591359944),
        (JxlAcStrategyType.Afv2, 4, 0.81779489591359944),
        (JxlAcStrategyType.Afv3, 4, 0.81779489591359944),
    ];

    private static readonly (JxlAcStrategyType Type, byte Priority, float Factor)[] Merges =
    [
        (JxlAcStrategyType.Dct16X8, 2, Mul16X8),
        (JxlAcStrategyType.Dct8X16, 2, Mul16X8),
        (JxlAcStrategyType.Dct16X32, 4, Mul16X32),
        (JxlAcStrategyType.Dct32X16, 4, Mul16X32),
        (JxlAcStrategyType.Dct64X32, 6, Mul64X32),
        (JxlAcStrategyType.Dct32X64, 6, Mul64X32),
    ];

    // The weight of each channel's loss, inside its eighth root.
    private static readonly float[] ChannelMul = [(float)Math.Pow(10.2, 8.0), 1, (float)Math.Pow(1.03, 8.0)];

    private readonly JxlVarDctState _state;
    private readonly JxlXybImage _image;
    private readonly JxlQuantAnalysis _analysis;
    private readonly JxlSearchTables _tables;
    private readonly JxlForwardTransforms _forward = new();
    private readonly JxlInverseTransforms _inverse = new();
    private readonly (JxlAcStrategyType Type, float Factor)[] _candidates;
    private readonly bool _unaligned;
    private readonly float _factor8X8;
    private readonly float _lossMultiplier;
    private readonly float _zerosMultiplier;
    private readonly float _costDelta;

    private readonly float[] _coefficients = new float[3 * MaxArea];
    private readonly float[] _errors = new float[3 * MaxArea];
    private readonly float[] _pixels = new float[MaxArea];
    private readonly float[] _entropy = new float[TileDim * TileDim];
    private readonly byte[] _priority = new byte[TileDim * TileDim];
    private readonly float[] _factors = new float[3];
    private JxlBlockRect _tile;

    public JxlStrategySearch(
        JxlVarDctState state,
        JxlXybImage image,
        JxlQuantAnalysis analysis,
        JxlSearchTables tables,
        JxlEncoderParameters parameters
    )
    {
        _state = state;
        _image = image;
        _analysis = analysis;
        _tables = tables;
        float distance = parameters.Distance;
        _candidates =
        [
            .. Transforms8X8
                .Where(transform => transform.MaxTier >= parameters.SpeedTier)
                .Select(transform => (transform.Type, Factor8X8(transform.Type, transform.Factor, distance))),
        ];

        // Every tier below libjxl's Hare.
        _unaligned = parameters.SpeedTier < 5;
        _factor8X8 = 1.0f + ((float)-0.4 / (distance + (float)1.4));

        const float bias = (float)0.13731742964354549;
        float ratio = (distance + bias) / (1.0f + bias);
        _lossMultiplier = (float)1.2 * Power(ratio, (float)0.33677806662454718);
        _zerosMultiplier = (float)9.3089059022677905 * Power(ratio, (float)0.50990926717963703);
        _costDelta = (float)10.833273317067883 * Power(ratio, (float)0.36702940662370243);
    }

    // ProcessRectACS.
    public void Search(int tileX, int tileY)
    {
        _tile = JxlTileSearch.TileBlocks(_state, tileX, tileY);
        int index = (tileY * _state.TilesX) + tileX;
        _factors[0] = _state.YToX[index] * (1.0f / 84);
        _factors[1] = 0;
        _factors[2] = 1.0f + (_state.YToB[index] * (1.0f / 84));
        Array.Clear(_entropy);
        Array.Clear(_priority);

        for (int y = 0; y < _tile.Height; y++)
        {
            for (int x = 0; x < _tile.Width; x++)
            {
                FindBest8X8(x, y);
            }
        }

        foreach (var (type, priority, factor) in Merges)
        {
            int columns = JxlAcStrategy.CoveredBlocksX(type);
            int rows = JxlAcStrategy.CoveredBlocksY(type);
            for (int y = 0; y + rows <= _tile.Height; y += rows)
            {
                for (int x = 0; x + columns <= _tile.Width; x += columns)
                {
                    Merge(type, priority, factor, x, y);
                }
            }
        }

        if (_unaligned)
        {
            MergeUnaligned();
        }
    }

    private static float Power(float value, float exponent) => (float)Math.Pow(value, exponent);

    // FindBest8x8Transform's factor on a candidate's bits: at high quality it favours DCT2X2 and the identity, at low
    // quality it avoids the transforms of parts of a block.
    private static float Factor8X8(JxlAcStrategyType type, double factor, float distance)
    {
        float result = (float)(factor / Transforms8X8[0].Factor);
        bool pixelLike = type is JxlAcStrategyType.Dct2X2 or JxlAcStrategyType.Identity;
        if (pixelLike && distance < 5.0f)
        {
            float weight = (float)Math.Pow((5.0f - distance) / 5.0f, 2.0);
            result -= (float)0.4 * weight;
        }

        if (!pixelLike && type != JxlAcStrategyType.Dct && distance > 4.0f)
        {
            float weight = distance < 12.0f ? (float)((12.0 - 4.0) / (distance - 4.0)) : 1.0f;
            result += 0.5f * weight;
        }

        return result;
    }

    private void FindBest8X8(int x, int y)
    {
        JxlAcStrategyType best = JxlAcStrategyType.Dct;
        float bestCost = (float)1e30;
        foreach (var (type, factor) in _candidates)
        {
            float cost = EstimateCost(type, factor, x, y, bestCost);
            if (cost < bestCost)
            {
                best = type;
                bestCost = cost;
            }
        }

        SetStrategy(x, y, best);
        _entropy[(y * TileDim) + x] = bestCost * _factor8X8;
    }

    // One position of the merge loop. Whole squares of 2, 4 and 8 blocks are divided once, at the turn of the wide half,
    // which weighs the tall one too; only what is left at the picture's edge is tried alone.
    private void Merge(JxlAcStrategyType type, byte priority, float factor, int x, int y)
    {
        switch (type)
        {
            case JxlAcStrategyType.Dct8X16 when Fits(2, x, y):
                if (y % 2 == 0)
                {
                    DivideSquare(2, x, y, factor, Mul16X16);
                }

                return;
            case JxlAcStrategyType.Dct16X32 when Fits(4, x, y) && y % 4 == 0:
                DivideSquare(4, x, y, factor, Mul32X32);
                return;
            case JxlAcStrategyType.Dct32X64 when Fits(8, x, y):
                DivideSquare(8, x, y, factor, Mul64X64);
                return;
            case JxlAcStrategyType.Dct16X8 when Fits(2, x, y) || x % 2 != 0:
            case JxlAcStrategyType.Dct32X16 when Fits(4, x, y) || x % 4 != 0:
            case JxlAcStrategyType.Dct8X16 when y % 2 != 0:
            case JxlAcStrategyType.Dct16X32 when y % 4 != 0:
                return;
            default:
                TryMerge(type, priority, factor, x, y);
                return;
        }
    }

    private bool Fits(int blocks, int x, int y) => y + blocks <= _tile.Height && x + blocks <= _tile.Width;

    // Squares of 2 blocks at the positions the merge loop does not visit, and squares of 4 at the even ones among those.
    private void MergeUnaligned()
    {
        for (int y = 0; y + 2 <= _tile.Height; y++)
        {
            for (int x = 0; x + 2 <= _tile.Width; x++)
            {
                if ((y | x) % 2 != 0)
                {
                    DivideSquare(2, x, y, Mul16X8, Mul16X16);
                }
            }
        }

        for (int y = 0; y + 4 <= _tile.Height; y += 2)
        {
            for (int x = 0; x + 4 <= _tile.Width; x += 2)
            {
                if ((y | x) % 4 != 0)
                {
                    DivideSquare(4, x, y, Mul16X32, Mul32X32);
                }
            }
        }
    }

    // TryMergeAcs.
    private void TryMerge(JxlAcStrategyType type, byte priority, float factor, int x, int y)
    {
        int columns = JxlAcStrategy.CoveredBlocksX(type);
        int rows = JxlAcStrategy.CoveredBlocksY(type);
        float current = 0;
        for (int row = y; row < y + rows; row++)
        {
            for (int column = x; column < x + columns; column++)
            {
                // A block of a transform of this size already: the two would overlap.
                if (_priority[(row * TileDim) + column] >= priority)
                {
                    return;
                }

                current += _entropy[(row * TileDim) + column];
            }
        }

        float cost = EstimateCost(type, factor, x, y, current);
        if (cost >= current)
        {
            return;
        }

        for (int row = y; row < y + rows; row++)
        {
            _priority.AsSpan((row * TileDim) + x, columns).Fill(priority);
        }

        Accept(type, x, y, cost);
    }

    // FindBestFirstLevelDivisionForSquare: a square of transforms, its left and right halves, its upper and lower halves,
    // or what is there, whichever costs least; each half is weighed against its own two quarters.
    private void DivideSquare(int blocks, int x, int y, float halfFactor, float squareFactor)
    {
        if (
            CrossesRow(x, y, blocks)
            || CrossesRow(x, y + blocks, blocks)
            || CrossesColumn(x, y, blocks)
            || CrossesColumn(x + blocks, y, blocks)
        )
        {
            return;
        }

        int half = blocks / 2;
        (JxlAcStrategyType tall, JxlAcStrategyType wide, JxlAcStrategyType square) = blocks switch
        {
            2 => (JxlAcStrategyType.Dct16X8, JxlAcStrategyType.Dct8X16, JxlAcStrategyType.Dct16X16),
            4 => (JxlAcStrategyType.Dct32X16, JxlAcStrategyType.Dct16X32, JxlAcStrategyType.Dct32X32),
            _ => (JxlAcStrategyType.Dct64X32, JxlAcStrategyType.Dct32X64, JxlAcStrategyType.Dct64X64),
        };

        Span<float> quarters = stackalloc float[4];
        quarters.Clear();
        for (int row = 0; row < blocks; row++)
        {
            for (int column = 0; column < blocks; column++)
            {
                quarters[(row / half * 2) + (column / half)] += _entropy[((y + row) * TileDim) + x + column];
            }
        }

        float leftNow = quarters[0] + quarters[2];
        float rightNow = quarters[1] + quarters[3];
        float topNow = quarters[0] + quarters[1];
        float bottomNow = quarters[2] + quarters[3];
        float left = float.MaxValue;
        float right = float.MaxValue;
        float top = float.MaxValue;
        float bottom = float.MaxValue;
        if (!CrossesColumn(x + half, y, blocks))
        {
            left = HalfCost(tall, halfFactor, x, y, leftNow);
            right = HalfCost(tall, halfFactor, x + half, y, rightNow);
        }

        if (!CrossesRow(x, y + half, blocks))
        {
            top = HalfCost(wide, halfFactor, x, y, topNow);
            bottom = HalfCost(wide, halfFactor, x, y + half, bottomNow);
        }

        float tallCost = Math.Min(left, leftNow) + Math.Min(right, rightNow);
        float wideCost = Math.Min(top, topNow) + Math.Min(bottom, bottomNow);
        float squareBound = Math.Min(tallCost, wideCost);
        float squareCost = EstimateCost(square, squareFactor, x, y, squareBound);
        if (squareCost < squareBound)
        {
            Accept(square, x, y, squareCost);
        }
        else if (tallCost < wideCost)
        {
            if (left < leftNow)
            {
                Accept(tall, x, y, left);
            }

            if (right < rightNow)
            {
                Accept(tall, x + half, y, right);
            }
        }
        else
        {
            if (top < topNow)
            {
                Accept(wide, x, y, top);
            }

            if (bottom < bottomNow)
            {
                Accept(wide, x, y + half, bottom);
            }
        }
    }

    // The cost of a half of the square; none when the block there has that transform already.
    private float HalfCost(JxlAcStrategyType type, float factor, int x, int y, float current) =>
        StrategyAt(x, y) >> 1 == (int)type ? float.MaxValue : EstimateCost(type, factor, x, y, current);

    // MultiBlockTransformCrossesHorizontalBoundary: whether a transform lies on both sides of the edge above row y,
    // between columns x and x + blocks.
    private bool CrossesRow(int x, int y, int blocks)
    {
        if (x >= _tile.Width || y >= _tile.Height || y % TileDim == 0)
        {
            return false;
        }

        int end = Math.Min(x + blocks, _tile.Width);
        while (x != 0 && (StrategyAt(x, y) & 1) == 0)
        {
            x--;
        }

        while (x < end)
        {
            int strategy = StrategyAt(x, y);
            if ((strategy & 1) == 0)
            {
                return true;
            }

            x += JxlAcStrategy.CoveredBlocksX((JxlAcStrategyType)(strategy >> 1));
        }

        return false;
    }

    // MultiBlockTransformCrossesVerticalBoundary: the same for the edge left of column x.
    private bool CrossesColumn(int x, int y, int blocks)
    {
        if (x >= _tile.Width || y >= _tile.Height || x % TileDim == 0)
        {
            return false;
        }

        int end = Math.Min(y + blocks, _tile.Height);
        while (y != 0 && (StrategyAt(x, y) & 1) == 0)
        {
            y--;
        }

        while (y < end)
        {
            int strategy = StrategyAt(x, y);
            if ((strategy & 1) == 0)
            {
                return true;
            }

            y += JxlAcStrategy.CoveredBlocksY((JxlAcStrategyType)(strategy >> 1));
        }

        return false;
    }

    // SetEntropyForTransform with AcStrategyImage::Set: the transform's first block holds its cost, the others 0.
    private void Accept(JxlAcStrategyType type, int x, int y, float cost)
    {
        for (int row = y; row < y + JxlAcStrategy.CoveredBlocksY(type); row++)
        {
            _entropy.AsSpan((row * TileDim) + x, JxlAcStrategy.CoveredBlocksX(type)).Clear();
        }

        _entropy[(y * TileDim) + x] = cost;
        SetStrategy(x, y, type);
    }

    private int StrategyAt(int x, int y) => _state.Strategy[((_tile.Y + y) * _state.XBlocks) + _tile.X + x];

    private void SetStrategy(int x, int y, JxlAcStrategyType type)
    {
        int first = ((_tile.Y + y) * _state.XBlocks) + _tile.X + x;
        for (int row = 0; row < JxlAcStrategy.CoveredBlocksY(type); row++)
        {
            _state
                .Strategy.AsSpan(first + (row * _state.XBlocks), JxlAcStrategy.CoveredBlocksX(type))
                .Fill((byte)((int)type << 1));
        }

        _state.Strategy[first] |= 1;
    }

    // EstimateEntropy: the bits of the transform's quantised coefficients times factor, plus the weighted eighth norm of
    // its masked error. A cost of at least bound may come back as any other value from bound on: only cheaper transforms
    // are used, and no part of the sum is negative.
    private float EstimateCost(JxlAcStrategyType type, float factor, int x, int y, float bound)
    {
        int columns = JxlAcStrategy.CoveredBlocksX(type);
        int rows = JxlAcStrategy.CoveredBlocksY(type);
        int size = columns * rows * 64;
        int blockX = _tile.X + x;
        int blockY = _tile.Y + y;
        int origin = ((blockY * _image.Stride) + blockX) * 8;
        float quant = QuantNorm(blockX, blockY, columns, rows);
        Span<float> luma = _coefficients.AsSpan(size, size);
        Span<(float Roots, float Zeros)> bits = stackalloc (float, float)[3];

        _forward.FromPixels(type, _image.Planes[1], origin, _image.Stride, luma);
        bits[1] = Quantise(type, 1, luma, luma, quant);
        if ((bits[1].Roots + bits[1].Zeros) * factor >= bound)
        {
            return bound;
        }

        float entropy = 0;
        for (int c = 0; c < 3; c++)
        {
            if (c != 1)
            {
                Span<float> chroma = _coefficients.AsSpan(c * size, size);
                _forward.FromPixels(type, _image.Planes[c], origin, _image.Stride, chroma);
                bits[c] = Quantise(type, c, chroma, luma, quant);
            }

            entropy += bits[c].Roots;
            entropy += bits[c].Zeros;
        }

        entropy *= factor;
        if (entropy >= bound)
        {
            return bound;
        }

        JxlFloat8 loss = JxlFloat8.Splat(0);
        for (int c = 0; c < 3; c++)
        {
            _inverse.ToPixels(type, _errors.AsSpan(c * size, size), _pixels.AsSpan(0, size), columns * 8);
            loss += JxlFloat8.Splat(ChannelMul[c]) * Loss(_pixels.AsSpan(0, size), columns, rows, origin);
        }

        float norm = (float)(Math.Pow(JxlFloat8.Sum(loss) / size, 1.0 / 8.0) * size / quant);
        return entropy + (_lossMultiplier * norm);
    }

    // The quant field over a transform: its value, the larger of two, or the sixteenth norm of more, so that a large
    // transform keeps to what its busiest block needs.
    private float QuantNorm(int blockX, int blockY, int columns, int rows)
    {
        float[] field = _analysis.Field;
        int first = (blockY * _state.XBlocks) + blockX;
        if (columns * rows == 1)
        {
            return field[first];
        }

        if (columns * rows == 2)
        {
            return Math.Max(field[first], field[first + (rows == 2 ? _state.XBlocks : 1)]);
        }

        float sum = 0;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                float value = field[first + (y * _state.XBlocks) + x];
                value *= value;
                value *= value;
                value *= value;
                sum += value * value;
            }
        }

        sum /= columns * rows;
        return JxlFastMath.FastPowf(JxlFloat8.Splat(sum), JxlFloat8.Splat(1.0f / 16.0f)).Value.ToScalar();
    }

    // Quantises one channel, leaves the dequantised error of each coefficient in _errors, and gives the two parts of its
    // estimated bits: from the square roots of the levels, and from the count of the others than 0.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private (float Roots, float Zeros) Quantise(
        JxlAcStrategyType type,
        int channel,
        ReadOnlySpan<float> coefficients,
        ReadOnlySpan<float> luma,
        float quant
    )
    {
        int size = coefficients.Length;
        ref float values = ref MemoryMarshal.GetReference(coefficients);
        ref float lumaValues = ref MemoryMarshal.GetReference(luma[..size]);
        ref float inverse = ref MemoryMarshal.GetReference(_tables.Inverse(type).AsSpan(channel * size, size));
        ref float steps = ref MemoryMarshal.GetReference(_tables.Steps(type).AsSpan(channel * size, size));
        ref float errors = ref MemoryMarshal.GetReference(_errors.AsSpan(channel * size, size));
        JxlFloat8 correlation = JxlFloat8.Splat(_factors[channel]);
        JxlFloat8 scale = JxlFloat8.Splat(quant);
        JxlFloat8 zero = JxlFloat8.Splat(0);
        JxlFloat8 one = JxlFloat8.Splat(1);
        JxlFloat8 roots = zero;
        JxlFloat8 nonZeros = zero;
        for (nuint i = 0; i < (nuint)size; i += (nuint)JxlFloat8.Count)
        {
            JxlFloat8 predicted = JxlFloat8.Load(ref lumaValues, i) * correlation;
            JxlFloat8 value = (JxlFloat8.Load(ref values, i) - predicted) * (JxlFloat8.Load(ref inverse, i) * scale);
            JxlFloat8 rounded = new(Vector256.Round(value.Value));
            JxlFloat8.Store(JxlFloat8.Load(ref steps, i) * (value - rounded), ref errors, i);
            JxlFloat8 level = JxlFloat8.Abs(rounded);
            roots = JxlFloat8.Sqrt(level) + roots;
            nonZeros += JxlFloat8.IfLessOrEqual(level, zero, zero, one);
        }

        // The bits of the count, and those of the count's own size.
        int countBits = CeilLog2((int)JxlFloat8.Sum(nonZeros) + 1) + 1;
        return (_costDelta * JxlFloat8.Sum(roots), _zerosMultiplier * (CeilLog2(countBits + 17) + countBits));
    }

    private static int CeilLog2(int value) => BitOperations.Log2((uint)value - 1) + (value > 1 ? 1 : 0);

    // The sum over the transform's samples of the eighth power of the masked error, block after block.
    private JxlFloat8 Loss(ReadOnlySpan<float> pixels, int columns, int rows, int origin)
    {
        int stride = _image.Stride;
        ref float mask = ref MemoryMarshal.GetReference(
            _analysis.Mask1X1.AsSpan(origin, (((rows * 8) - 1) * stride) + (columns * 8))
        );
        ref float error = ref MemoryMarshal.GetReference(pixels[..(columns * rows * 64)]);
        JxlFloat8 sum = JxlFloat8.Splat(0);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                for (int y = row * 8; y < (row + 1) * 8; y++)
                {
                    JxlFloat8 value =
                        JxlFloat8.Abs(JxlFloat8.Load(ref mask, (nuint)((y * stride) + (column * 8))))
                        * JxlFloat8.Load(ref error, (nuint)(((y * columns) + column) * 8));
                    value *= value;
                    value *= value;
                    value *= value;
                    sum += value;
                }
            }
        }

        return sum;
    }
}
