// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_chroma_from_luma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// CfLHeuristics: the factors that predict a tile's X and B coefficients from its Y ones best. One instance per thread.
internal sealed class JxlCorrelationSearch(JxlVarDctState state, JxlXybImage image, JxlSearchTables tables)
{
    private const int TileSamples = 64 * 64;
    private const float InvColorFactor = 1.0f / 84;
    private const float BaseX = 0.0f;
    private const float BaseB = 1.0f;
    private const float DistanceMultiplier = 1e-9f;

    private readonly JxlForwardTransforms _transforms = new();
    private readonly float[] _y = new float[TileSamples];
    private readonly float[] _x = new float[TileSamples];
    private readonly float[] _b = new float[TileSamples];

    // The tile's coefficients in quantisation steps: luma in the steps of X and in those of B, then X and B themselves.
    private readonly float[] _yForX = new float[TileSamples];
    private readonly float[] _yForB = new float[TileSamples];
    private readonly float[] _scaledX = new float[TileSamples];
    private readonly float[] _scaledB = new float[TileSamples];

    // ComputeTile: with final, over the chosen transforms, each scaled by its quant field; else over 8x8 ones.
    public void Search(int tileX, int tileY, bool final, bool fast)
    {
        JxlBlockRect tile = JxlTileSearch.TileBlocks(state, tileX, tileY);
        float scale = (float)(state.GlobalScale * (1.0 / 65536)) * 128;
        int count = 0;
        for (int y = tile.Y; y < tile.Y + tile.Height; y++)
        {
            for (int x = tile.X; x < tile.X + tile.Width; x++)
            {
                int block = (y * state.XBlocks) + x;
                JxlAcStrategyType strategy = JxlAcStrategyType.Dct;
                float quant = 1;
                if (final)
                {
                    if ((state.Strategy[block] & 1) == 0)
                    {
                        continue;
                    }

                    strategy = (JxlAcStrategyType)(state.Strategy[block] >> 1);
                    quant = scale * state.QuantField[block];
                }

                count += AddTransform(strategy, x, y, quant, count);
            }
        }

        int index = (tileY * state.TilesX) + tileX;
        state.YToX[index] = FindBestMultiplier(_yForX.AsSpan(0, count), _scaledX.AsSpan(0, count), BaseX, fast);
        state.YToB[index] = FindBestMultiplier(_yForB.AsSpan(0, count), _scaledB.AsSpan(0, count), BaseB, fast);
    }

    private int AddTransform(JxlAcStrategyType strategy, int blockX, int blockY, float quant, int count)
    {
        int size = JxlAcStrategy.CoveredBlocksX(strategy) * JxlAcStrategy.CoveredBlocksY(strategy) * 64;
        int origin = ((blockY * image.Stride) + blockX) * 8;
        _transforms.FromPixels(strategy, image.Planes[1], origin, image.Stride, _y);
        _transforms.FromPixels(strategy, image.Planes[0], origin, image.Stride, _x);
        _transforms.FromPixels(strategy, image.Planes[2], origin, image.Stride, _b);
        float[] inverse = tables.Inverse(strategy);
        Scale(_y, inverse.AsSpan(0, size), quant, _yForX.AsSpan(count, size));
        Scale(_x, inverse.AsSpan(0, size), quant, _scaledX.AsSpan(count, size));
        Scale(_y, inverse.AsSpan(2 * size, size), quant, _yForB.AsSpan(count, size));
        Scale(_b, inverse.AsSpan(2 * size, size), quant, _scaledB.AsSpan(count, size));
        return size;
    }

    private static void Scale(ReadOnlySpan<float> coefficients, ReadOnlySpan<float> inverse, float quant, Span<float> scaled)
    {
        ref float from = ref MemoryMarshal.GetReference(coefficients[..scaled.Length]);
        ref float weights = ref MemoryMarshal.GetReference(inverse[..scaled.Length]);
        ref float to = ref MemoryMarshal.GetReference(scaled);
        JxlFloat8 factor = JxlFloat8.Splat(quant);
        for (nuint i = 0; i < (nuint)scaled.Length; i += (nuint)JxlFloat8.Count)
        {
            JxlFloat8.Store(JxlFloat8.Load(ref from, i) * (factor * JxlFloat8.Load(ref weights, i)), ref to, i);
        }
    }

    private static sbyte FindBestMultiplier(ReadOnlySpan<float> luma, ReadOnlySpan<float> chroma, float baseFactor, bool fast)
    {
        float x = fast ? LeastSquares(luma, chroma, baseFactor) : Newton(luma, chroma, baseFactor);

        // A small factor costs larger transforms more in high frequencies near zero than it gains.
        const float towardsZero = (float)2.6;
        if (x >= towardsZero)
        {
            x -= towardsZero;
        }
        else if (x <= -towardsZero)
        {
            x += towardsZero;
        }
        else
        {
            x = 0;
        }

        return (sbyte)Math.Max(-128.0f, Math.Min(127.0f, MathF.Round(x, MidpointRounding.AwayFromZero)));
    }

    private static float LeastSquares(ReadOnlySpan<float> luma, ReadOnlySpan<float> chroma, float baseFactor)
    {
        ref float m = ref MemoryMarshal.GetReference(luma);
        ref float s = ref MemoryMarshal.GetReference(chroma[..luma.Length]);
        JxlFloat8 inverseFactor = JxlFloat8.Splat(InvColorFactor);
        JxlFloat8 baseValue = JxlFloat8.Splat(baseFactor);
        JxlFloat8 squares = JxlFloat8.Splat(0);
        JxlFloat8 products = squares;
        for (nuint i = 0; i < (nuint)luma.Length; i += (nuint)JxlFloat8.Count)
        {
            JxlFloat8 value = JxlFloat8.Load(ref m, i);
            JxlFloat8 a = inverseFactor * value;
            JxlFloat8 b = (baseValue * value) - JxlFloat8.Load(ref s, i);
            squares = JxlFloat8.MulAdd(a, a, squares);
            products = JxlFloat8.MulAdd(a, b, products);
        }

        return -JxlFloat8.Sum(products) / (JxlFloat8.Sum(squares) + (luma.Length * DistanceMultiplier * 0.5f));
    }

    // At most 20 Newton steps with differences over a wide interval for the second derivative, because the exact one is
    // too noisy.
    private static float Newton(ReadOnlySpan<float> luma, ReadOnlySpan<float> chroma, float baseFactor)
    {
        const float interval = 100;
        const float clamp = 20.0f;
        const float stabilizer = (float)0.85;
        float x = 0;
        for (int i = 0; i < 20; i++)
        {
            float slope = Slope(luma, chroma, baseFactor, x, interval, out float above, out float below);
            float curvature = (above - below) / (2 * interval);
            float step = slope / (curvature + stabilizer);
            x -= Math.Min(clamp, Math.Max(-clamp, step));
            if (Math.Abs(step) < 3e-3)
            {
                break;
            }
        }

        return x;
    }

    // CFLFunction::Compute: the derivative at x, x + interval and x - interval of the cost, a third of the sum of
    // (|residual| + 1)^2 - 1 over the residuals below the threshold, with a small penalty on x.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static float Slope(
        ReadOnlySpan<float> luma,
        ReadOnlySpan<float> chroma,
        float baseFactor,
        float x,
        float interval,
        out float above,
        out float below
    )
    {
        const float coefficient = 1.0f / 3;
        float penalty = 2 * DistanceMultiplier * luma.Length;
        ref float m = ref MemoryMarshal.GetReference(luma);
        ref float s = ref MemoryMarshal.GetReference(chroma[..luma.Length]);
        JxlFloat8 inverseFactor = JxlFloat8.Splat(InvColorFactor);
        JxlFloat8 baseValue = JxlFloat8.Splat(baseFactor);
        JxlFloat8 twice = JxlFloat8.Splat(coefficient * 2.0f);
        JxlFloat8 zero = JxlFloat8.Splat(0);
        JxlFloat8 atX = JxlFloat8.Splat(x);
        JxlFloat8 atAbove = JxlFloat8.Splat(x + interval);
        JxlFloat8 atBelow = JxlFloat8.Splat(x - interval);
        JxlFloat8 sum = zero;
        JxlFloat8 sumAbove = zero;
        JxlFloat8 sumBelow = zero;
        for (nuint i = 0; i < (nuint)luma.Length; i += (nuint)JxlFloat8.Count)
        {
            JxlFloat8 value = JxlFloat8.Load(ref m, i);
            JxlFloat8 a = inverseFactor * value;
            JxlFloat8 b = (baseValue * value) - JxlFloat8.Load(ref s, i);
            JxlFloat8 weight = twice * a;
            JxlFloat8 residual = JxlFloat8.MulAdd(a, atX, b);
            JxlFloat8 size = JxlFloat8.Abs(residual);

            // The threshold is on the residual at x for all three derivatives.
            sum += Kept(size, Derivative(residual, weight));
            sumAbove += Kept(size, Derivative(JxlFloat8.MulAdd(a, atAbove, b), weight));
            sumBelow += Kept(size, Derivative(JxlFloat8.MulAdd(a, atBelow, b), weight));
        }

        above = (penalty * (x + interval)) + JxlFloat8.Sum(sumAbove);
        below = (penalty * (x - interval)) + JxlFloat8.Sum(sumBelow);
        return (penalty * x) + JxlFloat8.Sum(sum);
    }

    // |residual| + 1 with the residual's sign, times weight. A negative zero counts as positive.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JxlFloat8 Derivative(JxlFloat8 residual, JxlFloat8 weight) =>
        weight * (residual + JxlFloat8.CopySign(JxlFloat8.Splat(1), residual + JxlFloat8.Splat(0)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JxlFloat8 Kept(JxlFloat8 size, JxlFloat8 slope) =>
        JxlFloat8.IfLess(size, JxlFloat8.Splat(100), slope, JxlFloat8.Splat(0));
}
