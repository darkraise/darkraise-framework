// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jfdctint.c and src/jidctint.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

/// <summary>What the forward and the inverse transform of libjpeg share in 16-bit lanes: sums of products in 32 bits.</summary>
internal static class JpegDctLanes
{
    private const int Fix0_298631336 = 2446;
    private const int Fix0_390180644 = 3196;
    private const int Fix0_899976223 = 7373;
    private const int Fix1_175875602 = 9633;
    private const int Fix1_501321110 = 12299;
    private const int Fix1_961570560 = 16069;
    private const int Fix2_053119869 = 16819;
    private const int Fix2_562915447 = 20995;
    private const int Fix3_072711026 = 25172;

    /// <summary>The odd part of both transforms: each input becomes the sum its name has in the scalar code.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Odd(
        Vector128<short> tmp4,
        Vector128<short> tmp5,
        Vector128<short> tmp6,
        Vector128<short> tmp7,
        out Wide out4,
        out Wide out5,
        out Wide out6,
        out Wide out7
    )
    {
        Vector128<short> z3 = tmp4 + tmp6,
            z4 = tmp5 + tmp7;
        Vector128<short> low = SimdOps.ZipLower(z3, z4),
            high = SimdOps.ZipUpper(z3, z4);
        Vector128<int> low3 = Sum(low, Fix1_175875602 - Fix1_961570560, Fix1_175875602),
            high3 = Sum(high, Fix1_175875602 - Fix1_961570560, Fix1_175875602),
            low4 = Sum(low, Fix1_175875602, Fix1_175875602 - Fix0_390180644),
            high4 = Sum(high, Fix1_175875602, Fix1_175875602 - Fix0_390180644);

        low = SimdOps.ZipLower(tmp4, tmp7);
        high = SimdOps.ZipUpper(tmp4, tmp7);
        out4.Low = Sum(low, Fix0_298631336 - Fix0_899976223, -Fix0_899976223) + low3;
        out4.High = Sum(high, Fix0_298631336 - Fix0_899976223, -Fix0_899976223) + high3;
        out7.Low = Sum(low, -Fix0_899976223, Fix1_501321110 - Fix0_899976223) + low4;
        out7.High = Sum(high, -Fix0_899976223, Fix1_501321110 - Fix0_899976223) + high4;

        low = SimdOps.ZipLower(tmp5, tmp6);
        high = SimdOps.ZipUpper(tmp5, tmp6);
        out5.Low = Sum(low, Fix2_053119869 - Fix2_562915447, -Fix2_562915447) + low4;
        out5.High = Sum(high, Fix2_053119869 - Fix2_562915447, -Fix2_562915447) + high4;
        out6.Low = Sum(low, -Fix2_562915447, Fix3_072711026 - Fix2_562915447) + low3;
        out6.High = Sum(high, -Fix2_562915447, Fix3_072711026 - Fix2_562915447) + high3;
    }

    /// <summary>The two values of each pair, by a weight each.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<int> Sum(Vector128<short> pairs, [ConstantExpected] int first, [ConstantExpected] int second) =>
        SimdOps.MultiplyAddAdjacent(pairs, Vector128.Create((first & 0xFFFF) | (second << 16)).AsInt16());

    /// <summary>Divided by 2 to the power of <paramref name="shift"/>, rounded, into 16 bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<short> Descale(Vector128<int> low, Vector128<int> high, [ConstantExpected] int shift)
    {
        Vector128<int> round = Vector128.Create(1 << (shift - 1));
        return Vector128.NarrowWithSaturation((low + round) >> shift, (high + round) >> shift);
    }

    /// <summary>Eight sums of 32 bits.</summary>
    internal struct Wide
    {
        public Vector128<int> Low;
        public Vector128<int> High;
    }
}
