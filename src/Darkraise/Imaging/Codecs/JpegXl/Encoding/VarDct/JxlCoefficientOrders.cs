// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_coeff_order.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The coefficient orders of a frame: chosen so that the coefficients most often 0 come last, and written as permutations
// of the natural order.
internal static class JxlCoefficientOrders
{
    // Orders of transforms over 32x32 pixels keep the natural order.
    private const uint Customizable = (1 << 7) - 1;

    private static readonly JxlU32 UsedOrders0 = JxlU32.Val(0x5F);
    private static readonly JxlU32 UsedOrders1 = JxlU32.Val(0x13);
    private static readonly JxlU32 UsedOrders2 = JxlU32.Val(0);
    private static readonly JxlU32 UsedOrders3 = JxlU32.BitsOffset(JxlCoeffOrder.NumOrders, 0);

    // ComputeUsedOrders and ComputeCoeffOrder.
    public static (uint Used, int[] Orders) Choose(JxlVarDctState state, int effort, CancellationToken cancellationToken)
    {
        uint strategies = 0;
        foreach (byte strategy in state.Strategy)
        {
            strategies |= 1u << (strategy >> 1);
        }

        uint appearing = 0;
        for (int type = 0; type < JxlAcStrategy.NumValidStrategies; type++)
        {
            appearing |= ((strategies >> type) & 1) << JxlCoeffOrder.StrategyOrder((JxlAcStrategyType)type);
        }

        uint used =
            effort <= JxlEncoderParameters.MinEffort ? appearing & 1
            : state.XBlocks < 5 && state.YBlocks < 5 ? 0
            : appearing & Customizable;
        int[] orders = new int[JxlCoeffOrder.Size(strategies)];
        int[] zeros = used == 0 ? [] : CountZeros(state, orders.Length, sampled: used == 1, cancellationToken);
        int[] natural = [];
        ulong[] keys = [];
        uint done = 0;
        for (int type = 0; type < JxlAcStrategy.NumValidStrategies; type++)
        {
            int order = JxlCoeffOrder.StrategyOrder((JxlAcStrategyType)type);
            uint bit = 1u << order;
            if ((appearing & ~done & bit) == 0)
            {
                continue;
            }

            done |= bit;
            cancellationToken.ThrowIfCancellationRequested();
            int covered = 1 << JxlAcStrategy.Log2CoveredBlocks((JxlAcStrategyType)type);
            int size = 64 * covered;
            if (natural.Length < size)
            {
                natural = new int[size];
                keys = new ulong[size];
            }

            JxlAcStrategy.NaturalCoeffOrder((JxlAcStrategyType)type, natural);
            bool isNatural = true;
            for (int c = 0; c < 3; c++)
            {
                int offset = JxlCoeffOrder.Offset(order, c);
                Span<int> target = orders.AsSpan(offset, size);
                natural.AsSpan(0, size).CopyTo(target);
                if ((used & bit) != 0)
                {
                    isNatural &= !Sort(target, zeros.AsSpan(offset, size), covered, keys);
                }
            }

            if (isNatural)
            {
                used &= ~bit;
            }
        }

        return (used, orders);
    }

    // EncodeCoeffOrders' tokens: for each used order and channel its permutation, as a Lehmer code.
    public static JxlTokenBuffer Tokenize(uint used, ReadOnlySpan<int> orders)
    {
        var tokens = new JxlTokenBuffer();
        int[] natural = [];
        int[] rank = [];
        for (int type = 0; type < JxlAcStrategy.NumValidStrategies; type++)
        {
            int order = JxlCoeffOrder.StrategyOrder((JxlAcStrategyType)type);
            if ((used & (1u << order)) == 0)
            {
                continue;
            }

            used &= ~(1u << order);
            int covered = 1 << JxlAcStrategy.Log2CoveredBlocks((JxlAcStrategyType)type);
            int size = 64 * covered;
            if (natural.Length < size)
            {
                natural = new int[size];
                rank = new int[size];
            }

            JxlAcStrategy.NaturalCoeffOrder((JxlAcStrategyType)type, natural);
            for (int i = 0; i < size; i++)
            {
                rank[natural[i]] = i;
            }

            for (int c = 0; c < 3; c++)
            {
                TokenizePermutation(orders.Slice(JxlCoeffOrder.Offset(order, c), size), rank, covered, tokens);
            }
        }

        return tokens;
    }

    // The orders' bits in the AC global section; nothing after the mask when every order is the natural one.
    public static void Write(JxlBitWriter writer, uint used, ReadOnlySpan<int> orders, CancellationToken cancellationToken)
    {
        writer.WriteU32(used, UsedOrders0, UsedOrders1, UsedOrders2, UsedOrders3);
        if (used == 0)
        {
            return;
        }

        JxlTokenBuffer tokens = Tokenize(used, orders);
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(
            new JxlHistogramParameters(),
            JxlPermutation.Contexts,
            [tokens],
            writer,
            cancellationToken
        );
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);
    }

    // How often each coefficient of each order is 0, at JxlCoeffOrder's offsets, over every transform or a fixed random
    // half of them. libjxl steps over a subsampled channel's blocks as if it had all of them, so its later blocks count as
    // 0; the port does the same.
    private static int[] CountZeros(JxlVarDctState state, int length, bool sampled, CancellationToken cancellationToken)
    {
        int[] zeros = new int[length];
        ulong s0 = 0x94D049BB133111EB;
        ulong s1 = 0xBF58476D1CE4E5B9;
        for (int group = 0; group < state.Coefficients.Length; group++)
        {
            JxlBlockRect blocks = state.GroupBlocks(group);
            int[][] coefficients = state.Coefficients[group];
            int position = 0;
            for (int y = 0; y < blocks.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (byte strategy in state.Strategy.AsSpan(((blocks.Y + y) * state.XBlocks) + blocks.X, blocks.Width))
                {
                    if ((strategy & 1) == 0)
                    {
                        continue;
                    }

                    var type = (JxlAcStrategyType)(strategy >> 1);
                    int size = 64 << JxlAcStrategy.Log2CoveredBlocks(type);
                    if (sampled)
                    {
                        // Xorshift128+. libjxl skips a transform without moving past its coefficients: the next sampled
                        // one reads the first coefficients not yet counted.
                        ulong bits = s0 + s1;
                        ulong previous = s0 ^ (s0 << 23);
                        s0 = s1;
                        s1 = previous ^ s1 ^ (previous >> 18) ^ (s1 >> 5);
                        if (bits >> 32 > uint.MaxValue / 2)
                        {
                            continue;
                        }
                    }

                    int order = JxlCoeffOrder.StrategyOrder(type);
                    for (int c = 0; c < 3; c++)
                    {
                        AddZeros(coefficients[c], position, zeros.AsSpan(JxlCoeffOrder.Offset(order, c), size));
                    }

                    position += size;
                }
            }
        }

        return zeros;
    }

    private static void AddZeros(int[] coefficients, int position, Span<int> zeros)
    {
        ReadOnlySpan<int> block = position < coefficients.Length ? coefficients.AsSpan(position) : [];
        block = block[..Math.Min(block.Length, zeros.Length)];
        for (int k = 0; k < block.Length; k++)
        {
            zeros[k] += block[k] == 0 ? 1 : 0;
        }

        foreach (ref int count in zeros[block.Length..])
        {
            count++;
        }
    }

    // Sorts a natural order by the zero counts, cut to few steps so that the order stays near the natural one; equal
    // counts keep their order. The lowest frequencies, the first covered, stay first. True when the order changed.
    private static bool Sort(Span<int> order, ReadOnlySpan<int> zeros, int covered, ulong[] keys)
    {
        float scale = (float)(1.0f / Math.Sqrt(order.Length));
        for (int i = 0; i < order.Length; i++)
        {
            uint count = i < covered ? 0 : (uint)((zeros[order[i]] * scale) + 0.1f);
            keys[i] = ((ulong)count << 32) | (uint)i;
        }

        Array.Sort(keys, 0, order.Length);
        int[] natural = order.ToArray();
        bool changed = false;
        for (int i = 0; i < order.Length; i++)
        {
            int from = (int)(uint)keys[i];
            order[i] = natural[from];
            changed |= from != i;
        }

        return changed;
    }

    // TokenizePermutation over ComputeLehmerCode: the entries past skip up to the last that is not 0.
    private static void TokenizePermutation(ReadOnlySpan<int> order, int[] rank, int skip, JxlTokenBuffer tokens)
    {
        int size = order.Length;
        uint[] code = new uint[size];
        uint[] tree = new uint[size + 1];
        for (int i = 0; i < size; i++)
        {
            uint value = (uint)rank[order[i]];
            uint taken = 0;
            for (uint at = value + 1; at != 0; at &= at - 1)
            {
                taken += tree[at];
            }

            code[i] = value - taken;
            for (uint at = value + 1; at <= size; at += at & (~at + 1))
            {
                tree[at]++;
            }
        }

        int end = size;
        while (end > skip && code[end - 1] == 0)
        {
            end--;
        }

        tokens.Add(Context((uint)size), (uint)(end - skip));
        uint last = 0;
        for (int i = skip; i < end; i++)
        {
            tokens.Add(Context(last), code[i]);
            last = code[i];
        }
    }

    // CoeffOrderContext.
    private static uint Context(uint value) =>
        (uint)Math.Min(value == 0 ? 0 : 1 + BitOperations.Log2(value), JxlPermutation.Contexts - 1);
}
