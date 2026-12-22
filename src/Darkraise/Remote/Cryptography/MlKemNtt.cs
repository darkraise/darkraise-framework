using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Cryptography;

// Arithmetic modulo q = 3329 and the number-theoretic transform of FIPS 203 4.3, on polynomials of 256 signed 16-bit
// coefficients. A coefficient stands for its remainder modulo q and need not be the smallest one, so each member says how
// large it may be: an overflow would pass unnoticed. Everything is an addition, a multiplication or a shift. No
// coefficient reaches a branch, an index or a division.
internal static class MlKemNtt
{
    public const int N = 256;
    public const int Q = 3329;

    // 1 / q modulo 2^16, as a signed number.
    private const short QInverse = -3327;

    // 2^32 modulo q: a Montgomery reduction of a product with it leaves a factor of 2^16.
    private const short MontgomerySquared = 1353;

    // 2^32 / 128 modulo q: the inverse transform's division by 128, with a factor of 2^16 left as well.
    private const short InverseScale = 1441;

    // 17^BitReverse7(i) * 2^16 modulo q, between -q/2 and q/2: the powers of the 256th root of unity in the order the
    // transform uses them (FIPS 203, appendix A), each with the factor a Montgomery reduction takes out again.
    // csharpier-ignore
    internal static ReadOnlySpan<short> Zetas =>
    [
        -1044, -758, -359, -1517, 1493, 1422, 287, 202, -171, 622, 1577, 182, 962, -1202, -1474, 1468,
        573, -1325, 264, 383, -829, 1458, -1602, -130, -681, 1017, 732, 608, -1542, 411, -205, -1571,
        1223, 652, -552, 1015, -1293, 1491, -282, -1544, 516, -8, -320, -666, -1618, -1162, 126, 1469,
        -853, -90, -271, 830, 107, -1421, -247, -951, -398, 961, -1508, -725, 448, -1065, 677, -1275,
        -1103, 430, 555, 843, -1251, 871, 1550, 105, 422, 587, 177, -235, -291, -460, 1574, 1653,
        -246, 778, 1159, -147, -777, 1483, -602, 1119, -1590, 644, -872, 349, 418, 329, -156, -75,
        817, 1097, 603, 610, 1322, -1285, -1465, 384, -1215, -136, 1218, -1335, -874, 220, -1187, -1659,
        -1185, -1530, -1278, 794, -1510, -854, -870, 478, -108, -308, 996, 991, 958, -1460, 1522, 1628,
    ];

    // a / 2^16 modulo q, between -q and q, both exclusive, for |a| < 2^15 * q. The arithmetic helpers ask to be inlined
    // because the native compiler, which has no profile, would make a call of each.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static short MontgomeryReduce(int a)
    {
        short multiple = (short)((short)a * QInverse);
        return (short)((a - (multiple * Q)) >> 16);
    }

    // a modulo q, between -(q - 1) / 2 and (q - 1) / 2, for every a: the multiplication and the shift divide by q and round.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static short BarrettReduce(short a)
    {
        const int Reciprocal = ((1 << 26) + (Q / 2)) / Q;
        int quotient = ((Reciprocal * a) + (1 << 25)) >> 26;
        return (short)(a - (quotient * Q));
    }

    public static void Reduce(Span<short> r)
    {
        for (int j = 0; j < r.Length; j++)
        {
            r[j] = BarrettReduce(r[j]);
        }
    }

    // The transform in place, for |r| < q. Each of the seven layers adds less than q, so the result stays below 8q.
    public static void Forward(Span<short> r)
    {
        ReadOnlySpan<short> zetas = Zetas;
        int k = 1;
        for (int length = N / 2; length >= 2; length /= 2)
        {
            for (int start = 0; start < N; start += 2 * length)
            {
                int zeta = zetas[k++];
                Span<short> low = r.Slice(start, length);
                Span<short> high = r.Slice(start + length, length);
                for (int j = 0; j < length; j++)
                {
                    short t = MontgomeryReduce(zeta * high[j]);
                    high[j] = (short)(low[j] - t);
                    low[j] = (short)(low[j] + t);
                }
            }
        }
    }

    // The inverse transform in place, for |r| < q, with the result below q too and multiplied by 2^16. A layer at most
    // doubles a coefficient, and 8q still fits 16 bits: one reduction after the third layer is enough for all seven.
    public static void Inverse(Span<short> r)
    {
        ReadOnlySpan<short> zetas = Zetas;
        int k = (N / 2) - 1;
        for (int length = 2; length <= N / 2; length *= 2)
        {
            for (int start = 0; start < N; start += 2 * length)
            {
                int zeta = zetas[k--];
                Span<short> low = r.Slice(start, length);
                Span<short> high = r.Slice(start + length, length);
                for (int j = 0; j < length; j++)
                {
                    int difference = high[j] - low[j];
                    low[j] = (short)(low[j] + high[j]);
                    high[j] = MontgomeryReduce(zeta * difference);
                }
            }

            if (length == 8)
            {
                Reduce(r);
            }
        }

        for (int j = 0; j < r.Length; j++)
        {
            r[j] = MontgomeryReduce(r[j] * InverseScale);
        }
    }

    // Adds the product of two transformed polynomials to 256 sums: 128 products of a0 + a1 X and b0 + b1 X modulo
    // X^2 - zeta, where the roots come in pairs of opposite sign. For 0 <= a < 2^12 and |b| <= q/2 one product adds less than
    // 2^12 * q to a sum, so eight of them still suit MontgomeryReduce.
    public static void MultiplyAdd(Span<int> sums, ReadOnlySpan<short> a, ReadOnlySpan<short> b)
    {
        ReadOnlySpan<short> zetas = Zetas[(N / 4)..];
        for (int i = 0; i < zetas.Length; i++)
        {
            int zeta = zetas[i];
            MultiplyAddPair(sums.Slice(4 * i, 2), a.Slice(4 * i, 2), b.Slice(4 * i, 2), zeta);
            MultiplyAddPair(sums.Slice((4 * i) + 2, 2), a.Slice((4 * i) + 2, 2), b.Slice((4 * i) + 2, 2), -zeta);
        }
    }

    // The sums of MultiplyAdd divided by 2^16, below q.
    public static void ReduceSums(Span<short> r, ReadOnlySpan<int> sums)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = MontgomeryReduce(sums[j]);
        }
    }

    // Multiplies every coefficient by 2^16, which undoes ReduceSums' division.
    public static void ToMontgomery(Span<short> r)
    {
        for (int j = 0; j < r.Length; j++)
        {
            r[j] = MontgomeryReduce(r[j] * MontgomerySquared);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MultiplyAddPair(Span<int> sums, ReadOnlySpan<short> a, ReadOnlySpan<short> b, int zeta)
    {
        sums[0] += (a[0] * b[0]) + (MontgomeryReduce(a[1] * b[1]) * zeta);
        sums[1] += (a[0] * b[1]) + (a[1] * b[0]);
    }
}
