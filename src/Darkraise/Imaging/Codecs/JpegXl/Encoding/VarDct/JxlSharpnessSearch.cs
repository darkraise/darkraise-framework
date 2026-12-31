// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_heuristics.cc, dec_group.cc, epf.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Render;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// ComputeARHeuristics: decodes the quantised frame and gives each block the sharpness that brings it nearest to the
// picture, with a preference for the sharpness of the blocks above and to the left.
internal sealed class JxlSharpnessSearch(
    JxlVarDctState state,
    JxlXybImage original,
    JxlQuantWeights weights,
    JxlQuantAnalysis analysis,
    JxlEncoderParameters parameters
)
{
    private const int BlockDim = 8;
    private const int BlockSize = BlockDim * BlockDim;
    private const byte DefaultSharpness = 4;
    private const float MinDistance = 0.5f;

    // The block rows filtered at a time. The passes together reach six rows, so a block row more on either side gives a
    // band the values it has in the whole picture.
    private const int BandBlocks = 32;

    private readonly int _width = original.Width;
    private readonly int _height = original.Height;
    private readonly JxlLoopFilter _filter = state.Header.LoopFilter;
    private readonly JxlDecodeBudget _budget = new(DecodeLimits.Default with { MaxDecompressedBytes = long.MaxValue });

    // dc receives the DC the decoder restores.
    public void Choose(float[][] dc, CancellationToken cancellationToken)
    {
        if (parameters.Distance < MinDistance || parameters.Effort < 6 || _filter.EpfIterations == 0)
        {
            Array.Fill(state.EpfSharpness, DefaultSharpness);
            return;
        }

        byte[] steps = parameters.Distance > 4.5f ? [0, 4] : [0, 2, 7];
        JxlDcQuantizer.Restore(state, parameters, dc);
        float[][] decoded = Decode(dc, cancellationToken);
        float[][] errors = [.. steps.Select(step => Errors(decoded, step, cancellationToken))];
        Search(steps, errors);
    }

    // ReconstructImage up to the edge-preserving filter: three planes of the picture's own size.
    private float[][] Decode(float[][] dc, CancellationToken cancellationToken)
    {
        float[] steps = new float[3];
        for (int c = 0; c < 3; c++)
        {
            steps[c] = JxlDcQuantizer.Step(state, c);
        }

        float[][] smoothed = JxlDcDequant.Smooth(steps, dc, state.XBlocks, state.YBlocks, count => new float[count]);
        int stride = original.Stride;
        var planes = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            planes[c] = new float[original.Planes[c].Length];
        }

        var decoder = new GroupDecoder(state, weights, smoothed, planes, stride);
        for (int group = 0; group < state.Coefficients.Length; group++)
        {
            decoder.Decode(group, cancellationToken);
        }

        if (_width != stride)
        {
            foreach (float[] plane in planes)
            {
                for (int y = 1; y < _height; y++)
                {
                    plane.AsSpan(y * stride, _width).CopyTo(plane.AsSpan(y * _width));
                }
            }
        }

        if (_filter.Gaborish)
        {
            JxlGaborishStage.Apply(_filter, planes, _width, _height, _budget, cancellationToken);
        }

        return planes;
    }

    // Each block's distance to the original, filtered with one sharpness everywhere. Sharpness 0 filters nothing.
    private float[] Errors(float[][] decoded, byte sharpness, CancellationToken cancellationToken)
    {
        float[] errors = new float[state.XBlocks * state.YBlocks];
        if (sharpness == 0)
        {
            AddErrors(decoded, 0, 0, state.YBlocks, errors, cancellationToken);
            return errors;
        }

        float[] sigma = InverseSigma(sharpness);
        float[] bandSigma = new float[state.XBlocks * Math.Min(BandBlocks + 2, state.YBlocks)];
        int most = _width * Math.Min((BandBlocks + 2) * BlockDim, _height);
        float[][] band = [new float[most], new float[most], new float[most]];
        for (int start = 0; start < state.YBlocks; start += BandBlocks)
        {
            int first = Math.Max(start - 1, 0);
            int end = Math.Min(start + BandBlocks, state.YBlocks);
            int last = Math.Min(end + 1, state.YBlocks);
            int top = first * BlockDim;
            int rows = Math.Min(last * BlockDim, _height) - top;
            for (int c = 0; c < 3; c++)
            {
                decoded[c].AsSpan(top * _width, rows * _width).CopyTo(band[c]);
            }

            sigma.AsSpan(first * state.XBlocks, (last - first) * state.XBlocks).CopyTo(bandSigma);
            JxlEpfStage.Apply(_filter, bandSigma, state.XBlocks, band, _width, rows, _budget, cancellationToken);
            AddErrors(band, first, start, end, errors, cancellationToken);
        }

        return errors;
    }

    // ComputeSigma for a frame of one sharpness.
    private float[] InverseSigma(byte sharpness)
    {
        float[] sigma = new float[state.XBlocks * state.YBlocks];
        float scale = JxlAcQuantizer.GlobalScale(state);
        for (int at = 0; at < sigma.Length; at++)
        {
            if ((state.Strategy[at] & 1) == 0)
            {
                continue;
            }

            var strategy = (JxlAcStrategyType)(state.Strategy[at] >> 1);
            float quant = _filter.EpfQuantMul / (scale * state.QuantField[at] * JxlEpfSigma.InvSigmaNum);
            float inverse = 1.0f / Math.Min(-1e-4f, quant * _filter.EpfSharpLut[sharpness]);
            for (int y = 0; y < JxlAcStrategy.CoveredBlocksY(strategy); y++)
            {
                sigma.AsSpan(at + (y * state.XBlocks), JxlAcStrategy.CoveredBlocksX(strategy)).Fill(inverse);
            }
        }

        return sigma;
    }

    // ComputeBlockL2Distance of the block rows from start to end; the first row of planes is block row first.
    private void AddErrors(float[][] planes, int first, int start, int end, float[] errors, CancellationToken cancellationToken)
    {
        for (int by = start; by < end; by++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int top = by * BlockDim;
            int rows = Math.Min(BlockDim, _height - top);
            for (int bx = 0; bx < state.XBlocks; bx++)
            {
                int left = bx * BlockDim;
                int columns = Math.Min(BlockDim, _width - left);
                float errorX = 0;
                float errorY = 0;
                float errorB = 0;
                for (int y = 0; y < rows; y++)
                {
                    int at = ((top + y) * original.Stride) + left;
                    int decoded = ((top - (first * BlockDim) + y) * _width) + left;
                    ReadOnlySpan<float> mask = analysis.Mask1X1.AsSpan(at, columns);
                    ReadOnlySpan<float> x0 = original.Planes[0].AsSpan(at, columns);
                    ReadOnlySpan<float> y0 = original.Planes[1].AsSpan(at, columns);
                    ReadOnlySpan<float> b0 = original.Planes[2].AsSpan(at, columns);
                    ReadOnlySpan<float> x1 = planes[0].AsSpan(decoded, columns);
                    ReadOnlySpan<float> y1 = planes[1].AsSpan(decoded, columns);
                    ReadOnlySpan<float> b1 = planes[2].AsSpan(decoded, columns);
                    for (int x = 0; x < columns; x++)
                    {
                        float weight = mask[x] * mask[x];
                        float differenceX = x0[x] - x1[x];
                        float differenceY = y0[x] - y1[x];
                        float differenceB = b0[x] - b1[x];
                        errorX += weight * differenceX * differenceX;
                        errorY += weight * differenceY * differenceY;
                        errorB += weight * differenceB * differenceB;
                    }
                }

                errors[(by * state.XBlocks) + bx] = (float)((12.339445295782363 * errorX) + (1.0 * errorY) + (0.2 * errorB));
            }
        }
    }

    // Two passes over the blocks: the best sharpness of each, or a neighbour's where the best is hardly better; then
    // again with each error divided by how often its sharpness was taken beside the same neighbours.
    private void Search(byte[] steps, float[][] errors)
    {
        byte[] sharpness = state.EpfSharpness;
        int[] stepOf = new int[8];
        for (int i = 0; i < steps.Length; i++)
        {
            stepOf[steps[i]] = i;
        }

        float distance = Math.Min(5.0f, parameters.Distance);
        float unfilteredFirst = 0.99663939685686753f - (0.007620386618483585f * distance);
        double better = 1.0 - (0.0083224805679680686f * distance);
        int[] taken = new int[9 * steps.Length];
        int[] totals = new int[9];
        Array.Fill(totals, 1);
        for (int at = 0; at < sharpness.Length; at++)
        {
            var (top, left) = Neighbours(sharpness, stepOf, at);
            float topError = errors[top][at];
            float leftError = errors[left][at];
            var (best, bestError) = (0, float.MaxValue);
            for (int i = 0; i < steps.Length; i++)
            {
                float error = i == 0 ? errors[i][at] * unfilteredFirst : errors[i][at];
                if (error < bestError)
                {
                    (best, bestError) = (i, error);
                }
            }

            int chosen =
                bestError < better * Math.Min(topError, leftError) ? best
                : topError < leftError ? top
                : left;
            sharpness[at] = steps[chosen];
            int context = (top * 3) + left;
            taken[(context * steps.Length) + chosen]++;
            totals[context]++;
        }

        float unfilteredSecond = (float)Math.Pow(0.97f, distance);
        float countWeight = 0.059588212153340203f + (0.10599497107315753f * distance);
        for (int at = 0; at < sharpness.Length; at++)
        {
            var (top, left) = Neighbours(sharpness, stepOf, at);
            int context = (top * 3) + left;
            var (best, bestError) = (0, float.MaxValue);
            for (int i = 0; i < steps.Length; i++)
            {
                float share = taken[(context * steps.Length) + i] * countWeight / totals[context];
                float error = errors[i][at] / (1.247544678665836f + (float)double.LogP1(share));
                if (i == 0)
                {
                    error *= unfilteredSecond;
                }

                if (error < bestError)
                {
                    (best, bestError) = (i, error);
                }
            }

            sharpness[at] = steps[best];
        }
    }

    // The steps of the blocks above and to the left; step 0 past the picture's edge.
    private (int Top, int Left) Neighbours(byte[] sharpness, int[] stepOf, int at) =>
        (
            at >= state.XBlocks ? stepOf[sharpness[at - state.XBlocks]] : 0,
            at % state.XBlocks != 0 ? stepOf[sharpness[at - 1]] : 0
        );

    // DecodeGroupForRoundtrip: the transforms of a group from their quantised coefficients to samples.
    private sealed class GroupDecoder(JxlVarDctState state, JxlQuantWeights weights, float[][] dc, float[][] planes, int stride)
    {
        // The largest transform the efforts here choose, 64x64.
        private const int MaxTransformSize = 64 * BlockSize;

        private readonly JxlTransforms _transforms = new();
        private readonly JxlColorCorrelation _correlation = new();
        private readonly float[] _block = new float[3 * MaxTransformSize];
        private readonly float _step = JxlAcQuantizer.InverseGlobalScale(state);
        private readonly float _scaleX = JxlAcQuantizer.MatrixScale(1 / 1.25f, state.Header.XQmScale);
        private readonly float _scaleB = JxlAcQuantizer.MatrixScale(1 / 1.25f, state.Header.BQmScale);

        public void Decode(int group, CancellationToken cancellationToken)
        {
            JxlBlockRect blocks = state.GroupBlocks(group);
            int next = 0;
            for (int y = blocks.Y; y < blocks.Y + blocks.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int x = blocks.X; x < blocks.X + blocks.Width; x++)
                {
                    int at = (y * state.XBlocks) + x;
                    if ((state.Strategy[at] & 1) == 0)
                    {
                        continue;
                    }

                    var strategy = (JxlAcStrategyType)(state.Strategy[at] >> 1);
                    int size = BlockSize << JxlAcStrategy.Log2CoveredBlocks(strategy);
                    int tile = ((y >> 3) * state.TilesX) + (x >> 3);
                    Dequantize(strategy, size, state.Coefficients[group], next, state.QuantField[at], tile);
                    int pixel = ((y * stride) + x) * BlockDim;
                    for (int c = 0; c < 3; c++)
                    {
                        _transforms.LowestFrequenciesFromDc(strategy, dc[c], at, state.XBlocks, _block, c * size);
                        _transforms.ToPixels(strategy, _block, c * size, planes[c], pixel, stride);
                    }

                    next += size;
                }
            }
        }

        // DequantLane.
        private void Dequantize(JxlAcStrategyType strategy, int size, int[][] levels, int next, int quant, int tile)
        {
            var (table, offset) = weights.Matrix(strategy, 0);
            ref float matrix = ref MemoryMarshal.GetReference(table.AsSpan(offset, 3 * size));
            ref float output = ref MemoryMarshal.GetReference(_block.AsSpan(0, 3 * size));
            ref int levelX = ref MemoryMarshal.GetReference(levels[0].AsSpan(next, size));
            ref int levelY = ref MemoryMarshal.GetReference(levels[1].AsSpan(next, size));
            ref int levelB = ref MemoryMarshal.GetReference(levels[2].AsSpan(next, size));
            ReadOnlySpan<float> bias = JxlAcQuantizer.QuantBias;
            JxlFloat8 oneX = JxlFloat8.Splat(bias[0]);
            JxlFloat8 oneY = JxlFloat8.Splat(bias[1]);
            JxlFloat8 oneB = JxlFloat8.Splat(bias[2]);
            JxlFloat8 numerator = JxlFloat8.Splat(bias[3]);
            float step = _step / quant;
            JxlFloat8 stepX = JxlFloat8.Splat(step * _scaleX);
            JxlFloat8 stepY = JxlFloat8.Splat(step);
            JxlFloat8 stepB = JxlFloat8.Splat(step * _scaleB);
            JxlFloat8 toX = JxlFloat8.Splat(_correlation.YToXRatio(state.YToX[tile]));
            JxlFloat8 toB = JxlFloat8.Splat(_correlation.YToBRatio(state.YToB[tile]));
            nuint length = (nuint)size;
            for (nuint k = 0; k < length; k += 8)
            {
                JxlFloat8 x = JxlAcQuantizer.Restore(JxlAcQuantizer.Levels(ref levelX, k), oneX, numerator);
                JxlFloat8 y = JxlAcQuantizer.Restore(JxlAcQuantizer.Levels(ref levelY, k), oneY, numerator);
                JxlFloat8 b = JxlAcQuantizer.Restore(JxlAcQuantizer.Levels(ref levelB, k), oneB, numerator);
                x *= JxlFloat8.Load(ref matrix, k) * stepX;
                y *= JxlFloat8.Load(ref matrix, length + k) * stepY;
                b *= JxlFloat8.Load(ref matrix, (2 * length) + k) * stepB;
                JxlFloat8.Store((toX * y) + x, ref output, k);
                JxlFloat8.Store(y, ref output, length + k);
                JxlFloat8.Store((toB * y) + b, ref output, (2 * length) + k);
            }
        }
    }
}
