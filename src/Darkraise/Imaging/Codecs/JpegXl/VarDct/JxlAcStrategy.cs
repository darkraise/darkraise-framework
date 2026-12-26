// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/ac_strategy.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// AcStrategyType: the transform of a varblock. Names give rows x columns of pixels.
internal enum JxlAcStrategyType : byte
{
    Dct = 0,
    Identity = 1,
    Dct2X2 = 2,
    Dct4X4 = 3,
    Dct16X16 = 4,
    Dct32X32 = 5,
    Dct16X8 = 6,
    Dct8X16 = 7,
    Dct32X8 = 8,
    Dct8X32 = 9,
    Dct32X16 = 10,
    Dct16X32 = 11,
    Dct4X8 = 12,
    Dct8X4 = 13,
    Afv0 = 14,
    Afv1 = 15,
    Afv2 = 16,
    Afv3 = 17,
    Dct64X64 = 18,
    Dct64X32 = 19,
    Dct32X64 = 20,
    Dct128X128 = 21,
    Dct128X64 = 22,
    Dct64X128 = 23,
    Dct256X256 = 24,
    Dct256X128 = 25,
    Dct128X256 = 26,
}

// AcStrategy and AcStrategyImage: the blocks each strategy covers and the image of strategies, one byte per block
// (the strategy shifted left once, its low bit set on a varblock's first block, 0xFF where none is set yet).
internal static class JxlAcStrategy
{
    public const int NumValidStrategies = 27;
    public const byte Invalid = 0xFF;

    private static ReadOnlySpan<byte> CoveredX =>
        [1, 1, 1, 1, 2, 4, 1, 2, 1, 4, 2, 4, 1, 1, 1, 1, 1, 1, 8, 4, 8, 16, 8, 16, 32, 16, 32];

    private static ReadOnlySpan<byte> CoveredY =>
        [1, 1, 1, 1, 2, 4, 2, 1, 4, 1, 4, 2, 1, 1, 1, 1, 1, 1, 8, 8, 4, 16, 16, 8, 32, 32, 16];

    private static ReadOnlySpan<byte> Log2Covered =>
        [0, 0, 0, 0, 2, 4, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 6, 5, 5, 8, 7, 7, 10, 9, 9];

    public static int CoveredBlocksX(JxlAcStrategyType type) => CoveredX[(int)type];

    public static int CoveredBlocksY(JxlAcStrategyType type) => CoveredY[(int)type];

    public static int Log2CoveredBlocks(JxlAcStrategyType type) => Log2Covered[(int)type];

    public static bool IsValid(int raw) => raw >= 0 && raw < NumValidStrategies;

    // CoeffOrderAndLut: the natural order of a varblock's coefficients, lowest frequencies first, as indices into its
    // coefficients (stored as min x max blocks of 8 x 8).
    public static void NaturalCoeffOrder(JxlAcStrategyType type, int[] order)
    {
        int cx = CoveredBlocksX(type);
        int cy = CoveredBlocksY(type);
        (cy, cx) = (Math.Min(cy, cx), Math.Max(cy, cx));
        int xs = cx / cy;
        int xsm = xs - 1;
        int xss = JxlBitReader.CeilLog2Nonzero((uint)xs);
        int cur = cx * cy;
        for (int i = 0; i < cx * 8; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                int x = j;
                int y = i - j;
                if (i % 2 != 0)
                {
                    (x, y) = (y, x);
                }

                if ((y & xsm) != 0)
                {
                    continue;
                }

                y >>= xss;
                int val = x < cx && y < cy ? (y * cx) + x : cur++;
                order[val] = (y * cx * 8) + x;
            }
        }

        for (int ip = (cx * 8) - 1; ip > 0; ip--)
        {
            int i = ip - 1;
            for (int j = 0; j <= i; j++)
            {
                int x = (cx * 8) - 1 - (i - j);
                int y = (cx * 8) - 1 - j;
                if (i % 2 != 0)
                {
                    (x, y) = (y, x);
                }

                if ((y & xsm) != 0)
                {
                    continue;
                }

                y >>= xss;
                order[cur++] = (y * cx * 8) + x;
            }
        }
    }
}
