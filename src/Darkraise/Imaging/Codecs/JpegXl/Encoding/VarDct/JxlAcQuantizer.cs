// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_group.cc, quantizer.h, quantizer-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// ComputeCoefficients: one group's transforms, quantised with a dead zone. Luma is quantised first and restored as the
// decoder restores it, so that chroma is predicted from the luma the decoder will have.
internal sealed class JxlAcQuantizer(
    JxlVarDctState state,
    JxlXybImage image,
    JxlQuantWeights weights,
    JxlForwardTransforms transforms,
    JxlEncoderParameters parameters
)
{
    private const int BlockDim = 8;
    private const int BlockSize = BlockDim * BlockDim;

    // The largest transform the efforts here choose, 64x64.
    private const int MaxTransformSize = 64 * BlockSize;

    // kQuantNormalizer.
    private const double ErrorNormalizer = 2.2942708343284721;

    // kDefaultQuantBias: what the decoder restores a quantised 1 to, per channel, and the numerator of what it takes off
    // a larger value.
    public static ReadOnlySpan<float> QuantBias =>
        [1.0f - 0.05465007330715401f, 1.0f - 0.07005449891748593f, 1.0f - 0.049935103337343655f, 0.145f];

    // kMul1 and kMul2, by the transform's size (ErrorRow) and channel: a transform's error is large when it is over the
    // first per coefficient plus the second per unit of the quantised magnitudes.
    private static ReadOnlySpan<double> ErrorPerCoefficient =>
        [
            0.22080615753848404,
            0.45797479824262011,
            0.29859235095977965,
            0.70109486510286834,
            0.16185281305512639,
            0.14387691730035473,
            0.114985964456218638,
            0.44656840441027695,
            0.10587658215149048,
            0.46849665264409396,
            0.41239077937781954,
            0.088667407767185444,
        ];

    private static ReadOnlySpan<double> ErrorPerMagnitude =>
        [
            0.27450281941822197,
            1.1255766549984996,
            0.98950459134128388,
            0.4652168675598285,
            0.40945807983455818,
            0.36581899811751367,
            0.28034972424715715,
            0.9182653201929738,
            1.5581531543057416,
            0.26873118114033728,
            0.68863712390392484,
            1.2082185408666786,
        ];

    private readonly float[]?[] _inverse = new float[JxlAcStrategy.NumValidStrategies][];
    private readonly float[] _block = new float[3 * MaxTransformSize];
    private readonly float _scale = GlobalScale(state);
    private readonly float[] _channelScale =
    [
        MatrixScale(1.25, state.Header.XQmScale),
        1.0f,
        MatrixScale(1.25, state.Header.BQmScale),
    ];

    // Quantizer::Scale.
    public static float GlobalScale(JxlVarDctState state) => (float)(state.GlobalScale * (1.0 / 65536));

    // Quantizer::InvGlobalScale.
    public static float InverseGlobalScale(JxlVarDctState state) => (float)(65536.0 / state.GlobalScale);

    // The factor a frame header's matrix scale stands for: 1.25 to divide by it in the encoder, its inverse in the
    // decoder.
    public static float MatrixScale(double step, uint headerScale) => (float)Math.Pow(step, headerScale - 2.0);

    // AdjustQuantBias, over eight quantised values. libjxl takes the processor's approximate reciprocal, whose bits differ
    // between processors; the division is exact here, which turns one coefficient of a photograph now and then.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Restore(JxlFloat8 level, JxlFloat8 one, JxlFloat8 numerator)
    {
        JxlFloat8 magnitude = JxlFloat8.Abs(level);
        JxlFloat8 zero = JxlFloat8.Splat(0);
        JxlFloat8 small = JxlFloat8.IfLess(zero, magnitude, JxlFloat8.CopySign(one, level), zero);
        JxlFloat8 large = level - (numerator * (JxlFloat8.Splat(1) / level));
        return JxlFloat8.IfLess(magnitude, JxlFloat8.Splat(1.125f), small, large);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Levels(ref int first, nuint offset) =>
        new(Vector256.ConvertToSingle(Vector256.LoadUnsafe(ref first, offset)));

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Quantize(int group, float[][] dc, CancellationToken cancellationToken)
    {
        JxlBlockRect blocks = state.GroupBlocks(group);
        int samples = blocks.Width * blocks.Height * BlockSize;
        int[][] output = [new int[samples], new int[samples], new int[samples]];
        var correlation = new JxlColorCorrelation();
        int next = 0;
        for (int y = blocks.Y; y < blocks.Y + blocks.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = blocks.X; x < blocks.X + blocks.Width; x++)
            {
                int at = (y * state.XBlocks) + x;
                byte strategy = state.Strategy[at];
                if ((strategy & 1) == 0)
                {
                    continue;
                }

                int tile = ((y >> 3) * state.TilesX) + (x >> 3);
                float toX = correlation.YToXRatio(state.YToX[tile]);
                float toB = correlation.YToBRatio(state.YToB[tile]);
                next += Transform((JxlAcStrategyType)(strategy >> 1), x, y, toX, toB, dc, output, next);
            }
        }

        state.Coefficients[group] = output;
    }

    // One transform to output[c][next]; returns the number of its coefficients.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int Transform(
        JxlAcStrategyType strategy,
        int blockX,
        int blockY,
        float toX,
        float toB,
        float[][] dc,
        int[][] output,
        int next
    )
    {
        var shape = new Shape(strategy);
        int size = shape.Size;
        int at = (blockY * state.XBlocks) + blockX;
        int pixel = ((blockY * image.Stride) + blockX) * BlockDim;
        Span<float> block = _block.AsSpan(0, 3 * size);
        for (int c = 0; c < 3; c++)
        {
            transforms.FromPixels(strategy, image.Planes[c], pixel, image.Stride, block.Slice(c * size, size));
        }

        Span<float> luma = block.Slice(size, size);
        transforms.DcFromLowestFrequencies(strategy, luma, dc[1], at, state.XBlocks);

        ReadOnlySpan<float> inverse = Inverse(strategy, size);
        int quant = QuantizeLuma(shape, inverse, block, state.QuantField[at], output[1].AsSpan(next, size));
        RestoreLuma(strategy, size, quant, output[1].AsSpan(next, size), luma);
        for (int c = 0; c < 3; c += 2)
        {
            Span<float> chroma = block.Slice(c * size, size);
            Subtract(luma, c == 0 ? toX : toB, chroma);
            Span<float> thresholds = [0.58f, 0.62f, 0.62f, 0.62f];
            if (shape.Blocks >= 4)
            {
                for (int i = 0; i < thresholds.Length; i++)
                {
                    thresholds[i] = Math.Max(thresholds[i] - (0.00744f * shape.Blocks), 0.5f);
                }
            }

            float scale = _scale * quant * _channelScale[c];
            Quantize(shape, chroma, inverse.Slice(c * size, size), scale, thresholds, output[c].AsSpan(next, size));
            transforms.DcFromLowestFrequencies(strategy, chroma, dc[c], at, state.XBlocks);
        }

        state.QuantField[at] = quant;
        return size;
    }

    // The first half of QuantizeRoundtripYBlockAC: returns the quant value the whole transform gets, the largest any
    // channel asks for.
    private int QuantizeLuma(Shape shape, ReadOnlySpan<float> inverse, ReadOnlySpan<float> block, int quant, Span<int> output)
    {
        int size = shape.Size;
        Span<float> thresholds = [0.56f, 0.62f, 0.62f, 0.62f];
        if (parameters.Effort >= 5)
        {
            int original = quant;
            quant = 0;
            Span<float> adjusted = stackalloc float[4];
            foreach (int c in (ReadOnlySpan<int>)[1, 0, 2])
            {
                adjusted[0] = 0.58f;
                adjusted[1..].Fill(0.64f);
                int wanted = Adjust(shape, c, block.Slice(c * size, size), inverse.Slice(c * size, size), original, adjusted);
                quant = Math.Max(quant, wanted);
                if (c == 1)
                {
                    adjusted.CopyTo(thresholds);
                }
            }
        }

        Quantize(shape, block.Slice(size, size), inverse.Slice(size, size), _scale * quant, thresholds, output);
        return quant;
    }

    // The second half of QuantizeRoundtripYBlockAC: the luma coefficients as the decoder restores them.
    private void RestoreLuma(JxlAcStrategyType strategy, int size, int quant, ReadOnlySpan<int> levels, Span<float> luma)
    {
        var (table, offset) = weights.Matrix(strategy, 1);
        ref float matrix = ref MemoryMarshal.GetReference(table.AsSpan(offset, size));
        ref int level = ref MemoryMarshal.GetReference(levels);
        ref float output = ref MemoryMarshal.GetReference(luma);
        JxlFloat8 step = JxlFloat8.Splat(InverseGlobalScale(state) / quant);
        JxlFloat8 one = JxlFloat8.Splat(QuantBias[1]);
        JxlFloat8 numerator = JxlFloat8.Splat(QuantBias[3]);
        for (nuint k = 0; k < (nuint)size; k += 8)
        {
            JxlFloat8 restored = Restore(Levels(ref level, k), one, numerator);
            JxlFloat8.Store(restored * JxlFloat8.Load(ref matrix, k) * step, ref output, k);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Subtract(ReadOnlySpan<float> luma, float factor, Span<float> chroma)
    {
        ref float from = ref MemoryMarshal.GetReference(luma);
        ref float to = ref MemoryMarshal.GetReference(chroma);
        JxlFloat8 ratio = JxlFloat8.Splat(factor);
        for (nuint k = 0; k < (nuint)chroma.Length; k += 8)
        {
            JxlFloat8.Store(JxlFloat8.Load(ref to, k) - (ratio * JxlFloat8.Load(ref from, k)), ref to, k);
        }
    }

    // QuantizeBlockAC: a value whose magnitude is under its quarter's threshold becomes 0, any other the nearest integer.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Quantize(
        Shape shape,
        ReadOnlySpan<float> block,
        ReadOnlySpan<float> inverse,
        float scale,
        ReadOnlySpan<float> thresholds,
        Span<int> output
    )
    {
        ref float input = ref MemoryMarshal.GetReference(block);
        ref float weight = ref MemoryMarshal.GetReference(inverse);
        ref int level = ref MemoryMarshal.GetReference(output);
        Vector256<float> multiplier = Vector256.Create(scale);
        for (int y = 0; y < shape.Rows; y++)
        {
            int half = y >= shape.Rows / 2 ? 2 : 0;
            Vector256<float> left = Vector256.Create(thresholds[half]);
            Vector256<float> right = Vector256.Create(thresholds[half + 1]);
            if (shape.Columns == BlockDim)
            {
                left = right = Vector256.Create(left.GetLower(), right.GetLower());
            }

            for (int x = 0; x < shape.Columns; x += 8)
            {
                nuint at = (nuint)((y * shape.Columns) + x);
                Vector256<float> value = Vector256.LoadUnsafe(ref weight, at) * multiplier * Vector256.LoadUnsafe(ref input, at);
                Vector256<float> threshold = x >= shape.Columns / 2 ? right : left;
                Vector256<float> kept = Vector256.GreaterThanOrEqual(Vector256.Abs(value), threshold);
                Vector256.ConvertToInt32(kept & Vector256.Round(value)).StoreUnsafe(ref level, at);
            }
        }
    }

    // AdjustQuantBlockAC: the quant value one channel wants for the transform and its dead zone, a threshold per quarter.
    // It counters known faults of large transforms, and the 8x8 blocks that show where few coefficients are left.
    private int Adjust(
        Shape shape,
        int channel,
        ReadOnlySpan<float> block,
        ReadOnlySpan<float> inverse,
        int quant,
        Span<float> thresholds
    )
    {
        if (
            shape.Strategy
            is JxlAcStrategyType.Identity
                or JxlAcStrategyType.Dct2X2
                or JxlAcStrategyType.Dct4X4
                or JxlAcStrategyType.Dct4X8
                or JxlAcStrategyType.Dct8X4
                or JxlAcStrategyType.Afv0
                or JxlAcStrategyType.Afv1
                or JxlAcStrategyType.Afv2
                or JxlAcStrategyType.Afv3
        )
        {
            return quant;
        }

        if (shape.Blocks > 1)
        {
            foreach (ref float threshold in thresholds)
            {
                threshold -= Math.Clamp(0.003f * shape.Blocks, 0f, 0.08f);
                if (threshold < 0.54)
                {
                    threshold = 0.54f;
                }
            }
        }

        Span<float> magnitudes = stackalloc float[4];
        Span<float> largestErrors = stackalloc float[4];
        magnitudes.Clear();
        largestErrors.Clear();
        var (errors, sum, highest) = Measure(
            shape,
            channel,
            block,
            inverse,
            _scale * quant,
            thresholds,
            magnitudes,
            largestErrors
        );

        if (channel == 1 && sum * 8 < shape.Blocks)
        {
            quant = KeepLargest(quant, magnitudes, largestErrors, thresholds);
        }

        // More accuracy for the highest frequencies where nothing of a medium frequency masks them.
        float all = magnitudes[0] + magnitudes[1] + magnitudes[2] + magnitudes[3] + 1;
        float weighted =
            (
                channel == 0 ? 70f
                : channel == 1 ? 30f
                : 60f
            ) * highest;
        if (weighted >= all)
        {
            quant = Capped((int)(quant + (weighted / all)));
        }

        if (shape.Strategy == JxlAcStrategyType.Dct && magnitudes[0] + magnitudes[1] + magnitudes[2] + magnitudes[3] < 11)
        {
            quant = Capped(quant + 1);
        }

        if (shape.Strategy >= JxlAcStrategyType.Dct16X16)
        {
            quant = RaiseForError(shape, channel, quant, errors, sum);
        }

        return LowerForActivity(shape, channel, quant, magnitudes, thresholds);
    }

    // Quantises as a trial. Returns the sum of the errors, of the magnitudes and of those of the highest frequencies, and
    // per quarter the magnitudes and, for luma, the largest value that became 0.
    private (float Errors, float Magnitudes, float Highest) Measure(
        Shape shape,
        int channel,
        ReadOnlySpan<float> block,
        ReadOnlySpan<float> inverse,
        float scale,
        ReadOnlySpan<float> thresholds,
        Span<float> magnitudes,
        Span<float> largestErrors
    )
    {
        float channelScale = _channelScale[channel];
        float errors = 0;
        float sum = 0;
        float highest = 0;
        for (int y = 0; y < shape.Rows; y++)
        {
            int half = y >= shape.Rows / 2 ? 2 : 0;
            ReadOnlySpan<float> row = block.Slice(y * shape.Columns, shape.Columns);
            ReadOnlySpan<float> rowInverse = inverse.Slice(y * shape.Columns, shape.Columns);
            for (int x = y < shape.BlocksY ? shape.BlocksX : 0; x < row.Length; x++)
            {
                int quarter = half + (x >= shape.Columns / 2 ? 1 : 0);
                float value = MathF.Abs(row[x] * (rowInverse[x] * scale * channelScale));
                float level = value < thresholds[quarter] ? 0 : MathF.Round(value);
                float error = MathF.Abs(value - level);
                errors += error;
                if (level == 0)
                {
                    if (channel == 1 && largestErrors[quarter] < error)
                    {
                        largestErrors[quarter] = error;
                    }

                    continue;
                }

                sum += level;
                magnitudes[quarter] += level;
                bool inCorner = y >= 7 * shape.BlocksY && x >= 7 * shape.BlocksX;
                bool onBorder = y == shape.Rows - 1 || x == shape.Columns - 1;
                if (inCorner || (onBorder && x >= 4 * shape.BlocksX && y >= 4 * shape.BlocksY))
                {
                    highest += value;
                }
            }
        }

        return (errors, sum, highest);
    }

    // For luma of which almost nothing is left: lowers the threshold of an empty quarter to the largest value it lost.
    private static int KeepLargest(
        int quant,
        ReadOnlySpan<float> magnitudes,
        ReadOnlySpan<float> largestErrors,
        Span<float> thresholds
    )
    {
        const double Limit = 0.46;
        const double Share = 0.9999;
        Span<bool> lost = stackalloc bool[4];
        for (int i = 0; i < lost.Length; i++)
        {
            lost[i] = magnitudes[i] == 0 && largestErrors[i] > Limit;
        }

        // libjxl has no cap here, but it reads the 257 it could write as 256.
        int raised = lost[1] || lost[2] || lost[3] ? Math.Min(quant + 1, JxlQuantizer.QuantMax) : quant;
        if (lost[3])
        {
            thresholds[3] = (float)(Share * largestErrors[3] * raised / quant);
        }
        else if (lost[1] || lost[2])
        {
            thresholds[1] = (float)(Share * Math.Max(largestErrors[1], largestErrors[2]) * raised / quant);
            thresholds[2] = thresholds[1];
        }
        else if (lost[0])
        {
            thresholds[0] = (float)(Share * largestErrors[0] * raised / quant);
        }

        return raised;
    }

    private static int RaiseForError(Shape shape, int channel, int quant, float errors, float magnitudes)
    {
        int row = shape.Strategy switch
        {
            JxlAcStrategyType.Dct16X16 => 0,
            JxlAcStrategyType.Dct32X16 or JxlAcStrategyType.Dct16X32 => 1,
            JxlAcStrategyType.Dct32X32 => 2,
            _ => 3,
        };
        errors = (float)(errors * ErrorNormalizer);
        magnitudes = (float)(magnitudes * ErrorNormalizer);
        int index = (row * 3) + channel;
        double expected = (ErrorPerCoefficient[index] * shape.Size) + (ErrorPerMagnitude[index] * magnitudes);
        return errors > expected ? Capped(quant + Math.Min((int)(errors / expected), 2)) : quant;
    }

    // Lowers the value where all quarters hold much.
    private static int LowerForActivity(
        Shape shape,
        int channel,
        int quant,
        ReadOnlySpan<float> magnitudes,
        Span<float> thresholds
    )
    {
        int activity = 15;
        foreach (float magnitude in magnitudes)
        {
            activity = Math.Min(activity, ((int)magnitude + (shape.Blocks / 2)) / shape.Blocks);
        }

        if (channel == 1)
        {
            foreach (ref float threshold in thresholds[1..])
            {
                threshold = (float)(threshold + (0.01 * activity));
            }
        }

        return Math.Max(quant - activity, Math.Max(4, quant / 2));
    }

    private static int Capped(int quant) => Math.Min(quant, JxlQuantizer.QuantMax - 1);

    // DequantMatrices::InvMatrix, 0 at the lowest frequencies, which the DC holds.
    private float[] Inverse(JxlAcStrategyType strategy, int size)
    {
        if (_inverse[(int)strategy] is { } known)
        {
            return known;
        }

        weights.EnsureComputed(1u << (int)strategy);
        float[] inverse = weights.InverseMatrix(strategy).AsSpan(0, 3 * size).ToArray();
        var shape = new Shape(strategy);
        for (int c = 0; c < 3; c++)
        {
            for (int y = 0; y < shape.BlocksY; y++)
            {
                inverse.AsSpan((c * size) + (y * shape.Columns), shape.BlocksX).Clear();
            }
        }

        _inverse[(int)strategy] = inverse;
        return inverse;
    }

    // CoefficientLayout: a transform's coefficients lie with its longer side along the rows.
    private readonly struct Shape(JxlAcStrategyType strategy)
    {
        public JxlAcStrategyType Strategy { get; } = strategy;

        public int BlocksX { get; } = Math.Max(JxlAcStrategy.CoveredBlocksX(strategy), JxlAcStrategy.CoveredBlocksY(strategy));

        public int BlocksY { get; } = Math.Min(JxlAcStrategy.CoveredBlocksX(strategy), JxlAcStrategy.CoveredBlocksY(strategy));

        public int Blocks => BlocksX * BlocksY;

        public int Columns => BlocksX * BlockDim;

        public int Rows => BlocksY * BlockDim;

        public int Size => Blocks * BlockSize;
    }
}
