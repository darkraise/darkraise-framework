// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/coeff_order.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// The coefficient orders of a pass: one per order kind and channel, the natural order or a permutation of it.
internal static class JxlCoeffOrder
{
    public const int NumOrders = 13;

    // kCoeffOrderOffset, in units of 64 coefficients: order kind o, channel c starts at Offset[3o + c].
    private static ReadOnlySpan<int> Offsets =>
        [
            0,
            1,
            2,
            3,
            4,
            5,
            6,
            10,
            14,
            18,
            34,
            50,
            66,
            68,
            70,
            72,
            76,
            80,
            84,
            92,
            100,
            108,
            172,
            236,
            300,
            332,
            364,
            396,
            652,
            908,
            1164,
            1292,
            1420,
            1548,
            2572,
            3596,
            4620,
            5132,
            5644,
            6156,
        ];

    // kStrategyOrder: the order kind of each strategy.
    private static ReadOnlySpan<byte> StrategyOrders =>
        [0, 1, 1, 1, 2, 3, 4, 4, 5, 5, 6, 6, 1, 1, 1, 1, 1, 1, 7, 8, 8, 9, 10, 10, 11, 12, 12];

    public static int StrategyOrder(JxlAcStrategyType type) => StrategyOrders[(int)type];

    public static int Offset(int order, int channel) => Offsets[(3 * order) + channel] * 64;

    // InitForAC's coeff_order_size: the orders the used strategies need.
    public static int Size(uint usedAcs)
    {
        int size = 0;
        for (int o = 0; o < JxlAcStrategy.NumValidStrategies; o++)
        {
            if ((usedAcs & (1u << o)) != 0)
            {
                size = Math.Max(size, Offsets[3 * (StrategyOrders[o] + 1)] * 64);
            }
        }

        return size;
    }

    // DecodeCoeffOrders: the orders of usedOrders read as permutations of the natural order, the other used ones
    // natural; an order no used strategy needs is read and dropped. The histograms are charged to budget.
    public static void Decode(JxlBitReader reader, uint usedOrders, uint usedAcs, int[] order, JxlDecodeBudget budget)
    {
        JxlEntropyDecoder? decoder = null;
        if (usedOrders != 0)
        {
            decoder = JxlEntropyDecoder.Read(
                reader,
                JxlPermutation.Contexts,
                long.MaxValue,
                bytes => budget.Charge(bytes, "coefficient order histograms")
            );
        }

        uint orderMask = 0;
        for (int o = 0; o < JxlAcStrategy.NumValidStrategies; o++)
        {
            if ((usedAcs & (1u << o)) != 0)
            {
                orderMask |= 1u << StrategyOrders[o];
            }
        }

        uint computed = 0;
        int[] natural = [];
        for (int o = 0; o < JxlAcStrategy.NumValidStrategies; o++)
        {
            int ord = StrategyOrders[o];
            if ((computed & (1u << ord)) != 0)
            {
                continue;
            }

            computed |= 1u << ord;
            var type = (JxlAcStrategyType)o;
            bool used = (orderMask & (1u << ord)) != 0;
            int llf = JxlAcStrategy.CoveredBlocksX(type) * JxlAcStrategy.CoveredBlocksY(type);
            int size = 64 * llf;
            if (used || (usedOrders & (1u << ord)) != 0)
            {
                if (natural.Length < size)
                {
                    natural = new int[size];
                }

                JxlAcStrategy.NaturalCoeffOrder(type, natural);
            }

            if ((usedOrders & (1u << ord)) == 0)
            {
                if (used)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        Array.Copy(natural, 0, order, Offset(ord, c), size);
                    }
                }
            }
            else
            {
                for (int c = 0; c < 3; c++)
                {
                    int[] permutation = JxlPermutation.Read(decoder!, llf, size);
                    if (!used)
                    {
                        continue;
                    }

                    int start = Offset(ord, c);
                    for (int k = 0; k < size; k++)
                    {
                        order[start + k] = natural[permutation[k]];
                    }
                }
            }
        }

        decoder?.CheckFinalState();
    }
}
