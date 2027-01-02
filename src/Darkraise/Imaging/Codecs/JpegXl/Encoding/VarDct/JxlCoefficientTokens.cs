// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_entropy_coder.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// TokenizeCoefficients: a group's coefficients as the entropy coder's symbols, per transform and channel (Y, X, B) the
// count of non-zeros, then the coefficients in order up to the last that is not 0.
internal static class JxlCoefficientTokens
{
    // The non-zeros predicted for the first block of a group.
    private const int DefaultNonZeros = 32;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static JxlTokenBuffer Tokenize(
        JxlVarDctState state,
        int group,
        ReadOnlySpan<int> orders,
        CancellationToken cancellationToken
    )
    {
        JxlBlockRect blocks = state.GroupBlocks(group);
        int count = blocks.Width * blocks.Height;

        // A transform's tokens are at most as many as its coefficients, because its first is never one.
        JxlToken[] scratch = ArrayPool<JxlToken>.Shared.Rent(3 * 64 * count);
        try
        {
            int written = Tokenize(state, group, blocks, orders, scratch, cancellationToken);
            var tokens = new JxlTokenBuffer();
            tokens.Replace(scratch.AsSpan(0, written).ToArray(), written);
            return tokens;
        }
        finally
        {
            ArrayPool<JxlToken>.Shared.Return(scratch);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Tokenize(
        JxlVarDctState state,
        int group,
        JxlBlockRect blocks,
        ReadOnlySpan<int> orders,
        Span<JxlToken> tokens,
        CancellationToken cancellationToken
    )
    {
        int[][] coefficients = state.Coefficients[group];
        JxlBlockContexts contexts = state.BlockContexts;
        var subsampling = state.Header.ChromaSubsampling;

        // The non-zeros of each channel's blocks, as the later ones are predicted from them.
        int plane = blocks.Width * blocks.Height;
        Span<byte> counts = stackalloc byte[3 * plane];
        Span<int> offsets = stackalloc int[3];
        offsets.Clear();
        int written = 0;
        for (int y = 0; y < blocks.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int row = ((blocks.Y + y) * state.XBlocks) + blocks.X;
            for (int x = 0; x < blocks.Width; x++)
            {
                byte strategy = state.Strategy[row + x];
                if ((strategy & 1) == 0)
                {
                    continue;
                }

                var type = (JxlAcStrategyType)(strategy >> 1);
                int order = JxlCoeffOrder.StrategyOrder(type);
                int log2 = JxlAcStrategy.Log2CoveredBlocks(type);
                int size = 64 << log2;
                int dcBucket = DcBucket(state, blocks.X + x, blocks.Y + y);
                foreach (int c in (ReadOnlySpan<int>)[1, 0, 2])
                {
                    int hshift = subsampling.HShift(c);
                    int vshift = subsampling.VShift(c);
                    if ((x & ((1 << hshift) - 1)) != 0 || (y & ((1 << vshift) - 1)) != 0)
                    {
                        continue;
                    }

                    int sx = x >> hshift;
                    Span<byte> channelCounts = counts.Slice(c * plane, plane)[((y >> vshift) * blocks.Width)..];
                    int predicted = Predict(counts.Slice(c * plane, plane), blocks.Width, sx, y >> vshift);

                    // The quant field is read at the block's column in its channel but its row in the frame, as the
                    // decoder does.
                    int context = contexts.Context(dcBucket, state.QuantField[row + sx], order, c);
                    ReadOnlySpan<int> block = coefficients[c].AsSpan(offsets[c], size);
                    offsets[c] += size;
                    int nonZeros = CountNonZeros(block, type);
                    byte share = (byte)((nonZeros + (1 << log2) - 1) >> log2);
                    for (int by = 0; by < JxlAcStrategy.CoveredBlocksY(type); by++)
                    {
                        channelCounts.Slice((by * blocks.Width) + sx, JxlAcStrategy.CoveredBlocksX(type)).Fill(share);
                    }

                    tokens[written++] = new JxlToken((uint)contexts.NonZeroContext(predicted, context), (uint)nonZeros);
                    written += TokenizeBlock(
                        block,
                        orders.Slice(JxlCoeffOrder.Offset(order, c), size),
                        nonZeros,
                        log2,
                        contexts.ZeroDensityOffset(context),
                        tokens[written..]
                    );
                }
            }
        }

        return written;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int TokenizeBlock(
        ReadOnlySpan<int> block,
        ReadOnlySpan<int> order,
        int nonZeros,
        int log2,
        int contextOffset,
        Span<JxlToken> tokens
    )
    {
        int covered = 1 << log2;
        int previous = nonZeros > block.Length / 16 ? 0 : 1;
        order = order[covered..];
        int k = 0;
        for (; k < order.Length && nonZeros != 0; k++)
        {
            int value = block[order[k]];
            int context = JxlBlockContextMap.ZeroDensityContext(nonZeros, covered + k, covered, log2, previous);
            tokens[k] = new JxlToken((uint)(contextOffset + context), (uint)((value << 1) ^ (value >> 31)));
            previous = value != 0 ? 1 : 0;
            nonZeros -= previous;
        }

        return k;
    }

    // NumNonZeroExceptLLF: the coefficients that are not 0, without the lowest frequencies.
    private static int CountNonZeros(ReadOnlySpan<int> block, JxlAcStrategyType type)
    {
        int nonZeros = block.Length - block.Count(0);
        int width = Math.Max(JxlAcStrategy.CoveredBlocksX(type), JxlAcStrategy.CoveredBlocksY(type));
        int height = Math.Min(JxlAcStrategy.CoveredBlocksX(type), JxlAcStrategy.CoveredBlocksY(type));
        for (int y = 0; y < height; y++)
        {
            nonZeros -= width - block.Slice(y * width * 8, width).Count(0);
        }

        return nonZeros;
    }

    // PredictFromTopAndLeft.
    private static int Predict(ReadOnlySpan<byte> counts, int stride, int x, int y)
    {
        int at = (y * stride) + x;
        return (x, y) switch
        {
            (0, 0) => DefaultNonZeros,
            (0, _) => counts[at - stride],
            (_, 0) => counts[at - 1],
            _ => (counts[at - stride] + counts[at - 1] + 1) / 2,
        };
    }

    // DequantDC's quant_dc of one block.
    private static int DcBucket(JxlVarDctState state, int x, int y)
    {
        int[][] thresholds = state.BlockContexts.DcThresholds;
        if (thresholds[0].Length + thresholds[1].Length + thresholds[2].Length == 0)
        {
            return 0;
        }

        return state.BlockContexts.DcBucket(At(0), At(1), At(2));

        int At(int channel)
        {
            var subsampling = state.Header.ChromaSubsampling;
            int hshift = subsampling.HShift(channel);
            return state.Dc[channel][((y >> subsampling.VShift(channel)) * (state.XBlocks >> hshift)) + (x >> hshift)];
        }
    }
}
