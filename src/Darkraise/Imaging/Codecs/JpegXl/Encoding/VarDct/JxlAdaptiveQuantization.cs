// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_adaptive_quantization.cc, enc_heuristics.cc, quantizer.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// What the quantisation analysis gives the later stages: Field and Mask have one value per block, Mask1X1 one per sample
// of the padded image. Below effort 5, Field holds one constant and the masks are empty.
internal sealed record JxlQuantAnalysis(float[] Field, float[] Mask, float[] Mask1X1);

internal static class JxlAdaptiveQuantization
{
    private const int BlockDim = 8;
    private const int TileDimInBlocks = 8;

    // The side in samples of the cells whose local contrast is averaged.
    private const int CellDim = 4;

    private const float AcQuant = 0.725f;
    private const float DcQuant = 1.095924047623553f;
    private const float DcQuantPow = 0.83f;
    private const int GlobalScaleDenom = 1 << 16;
    private const int GlobalScaleNumerator = 4096;

    private static ReadOnlySpan<float> MaskBlur =>
        [
            (float)0.25647067633737227,
            (float)0.2050056912354399075,
            (float)0.154082048668497307,
            (float)0.08149576591362004441,
            (float)0.0512750104812308467,
        ];

    // InitialQuantField, from the image before the inverse Gaborish. Below effort 5 the constant field, 0.79 over the
    // distance; from effort 5, a frame without Gaborish is analysed at 0.62 of its distance.
    public static JxlQuantAnalysis Analyse(
        JxlXybImage image,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        int blocksX = image.Stride / BlockDim;
        int blocksY = image.PaddedHeight / BlockDim;
        float[] field = new float[blocksX * blocksY];
        float[] mask = new float[field.Length];
        if (parameters.Effort < 5)
        {
            float quant = MeanQuant(parameters);
            Array.Fill(field, quant);
            Array.Fill(mask, JxlQuantMasking.StrategyMask(quant));
            return new JxlQuantAnalysis(field, mask, []);
        }

        float distance = parameters.Gaborish ? parameters.Distance : parameters.Distance * 0.62f;
        float[] mask1X1 = new float[image.Planes[1].Length];
        float[] cells = LocalContrast(image, mask1X1, cancellationToken);
        JxlSymmetricFilter.Apply(mask1X1, image.Stride, image.PaddedHeight, MaskBlur, cancellationToken);

        float scale = AcQuant / distance;
        float damping = distance < 2.0f ? 1.0f : Math.Max(1.0f - ((distance - 2.0f) / (14.0f - 2.0f)), 0);
        float mul = scale * damping;
        float add = (1.0f - damping) * (0.48f * scale);
        for (int y = 0; y < blocksY; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<float> row = field.AsSpan(y * blocksX, blocksX);
            JxlQuantMasking.Erode(cells, blocksX * 2, blocksY * 2, y, distance, row);
            for (int x = 0; x < row.Length; x++)
            {
                mask[(y * blocksX) + x] = JxlQuantMasking.StrategyMask(row[x]);
                int offset = ((y * image.Stride) + x) * BlockDim;
                float exponent = JxlQuantMasking.Exponent(row[x], image.Planes, offset, image.Stride);
                row[x] = (JxlQuantMasking.FastPow2(exponent * 1.442695041f) * mul) + add;
            }
        }

        return new JxlQuantAnalysis(field, mask, mask1X1);
    }

    // Sharpens the image so that the decoder's Gaborish filter gives it back.
    public static void InverseGaborish(JxlXybImage image, CancellationToken cancellationToken) =>
        JxlInverseGaborish.Apply(image, cancellationToken);

    // Sets the state's GlobalScale and QuantDc, which at these efforts follow from the distance and the effort alone.
    public static void SetGlobalScale(JxlVarDctState state, JxlEncoderParameters parameters)
    {
        // ComputeGlobalScaleAndQuant, without a deviation of the field.
        float quantDc = InitialQuantDc(parameters.Distance);
        float scale = Math.Clamp(GlobalScaleDenom * MeanQuant(parameters) / 5, 1, 1 << 15);
        int limit = (int)(quantDc * GlobalScaleNumerator * 1.6);
        state.GlobalScale = Math.Max(Math.Min((int)scale, limit), 1);
        state.QuantDc = (int)Math.Min(1 << 16, (quantDc * InverseGlobalScale(state)) + 0.5f);
    }

    // AdjustQuantField, then the raw field: gives the blocks of each transform of the tile one value, in the analysis and
    // in the state. The tile's strategies must be final.
    public static void FinishTile(
        JxlVarDctState state,
        JxlQuantAnalysis analysis,
        JxlEncoderParameters parameters,
        int tileX,
        int tileY
    )
    {
        // The maximum suits low distances and the mean high ones.
        float maximumShare = 1.0f;
        if (parameters.Distance > 1.54138f)
        {
            maximumShare = Math.Max(maximumShare - ((parameters.Distance - 1.54138f) * 0.56391f), 0);
        }

        float inverseScale = InverseGlobalScale(state);
        int startX = tileX * TileDimInBlocks;
        int startY = tileY * TileDimInBlocks;
        int endX = Math.Min(startX + TileDimInBlocks, state.XBlocks);
        int endY = Math.Min(startY + TileDimInBlocks, state.YBlocks);
        for (int y = startY; y < endY; y++)
        {
            for (int x = startX; x < endX; x++)
            {
                byte strategy = state.Strategy[(y * state.XBlocks) + x];
                if ((strategy & 1) != 0)
                {
                    FinishTransform(state, analysis.Field, (JxlAcStrategyType)(strategy >> 1), x, y, maximumShare, inverseScale);
                }
            }
        }
    }

    private static void FinishTransform(
        JxlVarDctState state,
        float[] field,
        JxlAcStrategyType strategy,
        int x,
        int y,
        float maximumShare,
        float inverseScale
    )
    {
        int first = (y * state.XBlocks) + x;
        int columns = JxlAcStrategy.CoveredBlocksX(strategy);
        int rows = JxlAcStrategy.CoveredBlocksY(strategy);
        float value = field[first];
        float mean = 0;
        for (int row = 0; row < rows; row++)
        {
            foreach (float quant in field.AsSpan(first + (row * state.XBlocks), columns))
            {
                mean += quant;
                value = Math.Max(value, quant);
            }
        }

        mean /= rows * columns;
        if (rows * columns >= 4)
        {
            value = (value * maximumShare) + ((1.0f - maximumShare) * mean);
        }

        // SetQuantFieldRect.
        int raw = (int)Math.Clamp((value * inverseScale) + 0.5f, 1.0f, JxlQuantizer.QuantMax);
        for (int row = 0; row < rows; row++)
        {
            field.AsSpan(first + (row * state.XBlocks), columns).Fill(value);
            state.QuantField.AsSpan(first + (row * state.XBlocks), columns).Fill(raw);
        }
    }

    // The value the global scale is chosen for, which is also the constant field.
    private static float MeanQuant(JxlEncoderParameters parameters) =>
        (float)((parameters.Effort < 5 ? 0.79 : 0.39) / parameters.Distance);

    private static float InitialQuantDc(float distance)
    {
        const float mul = (float)0.3;
        float power = (float)Math.Pow((1.0f / mul) * distance, DcQuantPow);
        float target = Math.Max(0.5f * distance, Math.Min(distance, mul * power));
        return Math.Min(DcQuant / target, 50.0f);
    }

    private static float InverseGlobalScale(JxlVarDctState state) => (float)((double)GlobalScaleDenom / state.GlobalScale);

    // The two readings of how far each sample is from the mean of its four neighbours in butteraugli's space: the inverse
    // of its logarithm for every sample, before the blur, and the masking it gives, averaged over cells of 4x4 samples
    // (ComputeTile). A neighbour past an edge is the edge sample itself.
    private static float[] LocalContrast(JxlXybImage image, float[] inverse, CancellationToken cancellationToken)
    {
        int width = image.Stride;
        int height = image.PaddedHeight;
        float[] cells = new float[width / CellDim * (height / CellDim)];
        float[] sums = new float[width];
        float[] row = new float[width + 2];
        ReadOnlySpan<float> plane = image.Planes[1];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            plane.Slice(y * width, width).CopyTo(row.AsSpan(1));
            row[0] = row[1];
            row[^1] = row[^2];
            ContrastRow(
                row,
                plane.Slice(Math.Max(y - 1, 0) * width, width),
                plane.Slice(Math.Min(y + 1, height - 1) * width, width),
                inverse.AsSpan(y * width, width),
                sums
            );
            if (y % CellDim == CellDim - 1)
            {
                Span<float> cellRow = cells.AsSpan(y / CellDim * (width / CellDim), width / CellDim);
                for (int x = 0; x < cellRow.Length; x++)
                {
                    ReadOnlySpan<float> four = sums.AsSpan(x * CellDim, CellDim);
                    cellRow[x] = (four[0] + four[1] + four[2] + four[3]) * 0.25f;
                }

                Array.Clear(sums);
            }
        }

        return cells;
    }

    private static void ContrastRow(
        ReadOnlySpan<float> center,
        ReadOnlySpan<float> above,
        ReadOnlySpan<float> below,
        Span<float> inverse,
        Span<float> sums
    )
    {
        // Moves the cubic root of the codec's space towards butteraugli's gamma of 2.6.
        var gammaOffset = JxlFloat8.Splat((float)0.019);
        var quarter = JxlFloat8.Splat(0.25f);
        var limit = JxlFloat8.Splat(0.2f);
        Span<float> logarithms = stackalloc float[JxlFloat8.Count];
        ref float centers = ref MemoryMarshal.GetReference(center);
        ref float aboves = ref MemoryMarshal.GetReference(above);
        ref float belows = ref MemoryMarshal.GetReference(below);
        ref float inverses = ref MemoryMarshal.GetReference(inverse);
        ref float totals = ref MemoryMarshal.GetReference(sums);
        for (nuint x = 0; x < (nuint)inverse.Length; x += (nuint)JxlFloat8.Count)
        {
            var sample = JxlFloat8.Load(ref centers, x + 1);
            var left = JxlFloat8.Load(ref centers, x);
            var right = JxlFloat8.Load(ref centers, x + 2);
            var up = JxlFloat8.Load(ref aboves, x);
            var down = JxlFloat8.Load(ref belows, x);
            var (numerator, denominator) = JxlQuantMasking.GammaRatio(sample + gammaOffset);
            JxlFloat8 gamma = numerator / denominator;

            // The reference adds the same four neighbours in two orders, one for each reading.
            JxlFloat8.Store(JxlFloat8.Abs(gamma * (sample - (quarter * (((down + up) + left) + right)))), logarithms);
            for (int i = 0; i < logarithms.Length; i++)
            {
                logarithms[i] = (float)double.LogP1(logarithms[i]);
            }

            JxlFloat8.Store(JxlFloat8.Splat(1) / (JxlFloat8.Load(logarithms) + JxlFloat8.Splat((float)0.01)), ref inverses, x);

            JxlFloat8 difference = gamma * (sample - (quarter * ((right + left) + (down + up))));
            difference = JxlFloat8.Min(difference * difference, limit);
            JxlFloat8.Store(JxlQuantMasking.MaskingSqrt(difference) + JxlFloat8.Load(ref totals, x), ref totals, x);
        }
    }
}
