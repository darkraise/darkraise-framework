// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/avg.c, aom_dsp/sad.c, aom_dsp/sse.c, aom_dsp/variance.c, av1/encoder/rdopt.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// The reductions behind Distortion's measures. Integer sums are exact or wrap as the scalar ones do, so every width
// gives the scalar result: a lane's 32-bit squares are folded into 64 bits every 64 columns (at most 16 squares of a
// 12-bit difference per lane), and the wrapping sums (SAD, SATD) wrap modulo 2^32 in any order.
internal static class DistortionSimd
{
    private const int FoldColumns = 64;

    // The sum of the differences a − b in sum and the sum of their squares.
    internal static ulong Differences(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height,
        out long sum
    ) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => DifferencesV256(a, aStride, b, bStride, width, height, out sum),
            SimdWidth.V128 => DifferencesV128(a, aStride, b, bStride, width, height, out sum),
            _ => DifferencesScalar(a, aStride, b, bStride, width, height, out sum),
        };

    internal static ulong DifferencesScalar(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height,
        out long sum
    )
    {
        sum = 0;
        ulong squares = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            for (int x = 0; x < width; x++)
            {
                int diff = rowA[x] - rowB[x];
                sum += diff;
                squares += (uint)(diff * diff);
            }
        }
        return squares;
    }

    internal static ulong DifferencesV128(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height,
        out long sum
    )
    {
        sum = 0;
        ulong squares = 0;
        int vectorWidth = width & ~7;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            int x = 0;
            while (x < vectorWidth)
            {
                int end = Math.Min(vectorWidth, x + FoldColumns);
                Vector128<int> sums = Vector128<int>.Zero;
                Vector128<int> sq = Vector128<int>.Zero;
                for (; x < end; x += 8)
                {
                    (Vector128<uint> aLo, Vector128<uint> aHi) = Vector128.Widen(Vector128.Create(rowA.Slice(x, 8)));
                    (Vector128<uint> bLo, Vector128<uint> bHi) = Vector128.Widen(Vector128.Create(rowB.Slice(x, 8)));
                    Vector128<int> dLo = aLo.AsInt32() - bLo.AsInt32();
                    Vector128<int> dHi = aHi.AsInt32() - bHi.AsInt32();
                    sums += dLo + dHi;
                    sq += dLo * dLo + dHi * dHi;
                }
                sum += Vector128.Sum(sums);
                squares += (uint)Vector128.Sum(sq);
            }
            for (; x < width; x++)
            {
                int diff = rowA[x] - rowB[x];
                sum += diff;
                squares += (uint)(diff * diff);
            }
        }
        return squares;
    }

    internal static ulong DifferencesV256(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height,
        out long sum
    )
    {
        if (width < 16)
            return DifferencesV128(a, aStride, b, bStride, width, height, out sum);
        sum = 0;
        ulong squares = 0;
        int vectorWidth = width & ~15;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            int x = 0;
            while (x < vectorWidth)
            {
                int end = Math.Min(vectorWidth, x + FoldColumns);
                Vector256<int> sums = Vector256<int>.Zero;
                Vector256<int> sq = Vector256<int>.Zero;
                for (; x < end; x += 16)
                {
                    (Vector256<uint> aLo, Vector256<uint> aHi) = Vector256.Widen(Vector256.Create(rowA.Slice(x, 16)));
                    (Vector256<uint> bLo, Vector256<uint> bHi) = Vector256.Widen(Vector256.Create(rowB.Slice(x, 16)));
                    Vector256<int> dLo = aLo.AsInt32() - bLo.AsInt32();
                    Vector256<int> dHi = aHi.AsInt32() - bHi.AsInt32();
                    sums += dLo + dHi;
                    sq += dLo * dLo + dHi * dHi;
                }
                sum += Vector256.Sum(sums);
                squares += (uint)Vector256.Sum(sq);
            }
            for (; x < width; x++)
            {
                int diff = rowA[x] - rowB[x];
                sum += diff;
                squares += (uint)(diff * diff);
            }
        }
        return squares;
    }

    internal static uint Sad(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int width, int height) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => SadV256(a, aStride, b, bStride, width, height),
            SimdWidth.V128 => SadV128(a, aStride, b, bStride, width, height),
            _ => SadScalar(a, aStride, b, bStride, width, height),
        };

    internal static uint SadScalar(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height
    )
    {
        uint sad = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                sad += (uint)Math.Abs(a[y * aStride + x] - b[y * bStride + x]);
        }
        return sad;
    }

    internal static uint SadV128(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int width, int height)
    {
        Vector128<uint> acc = Vector128<uint>.Zero;
        uint sad = 0;
        int vectorWidth = width & ~7;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            int x = 0;
            for (; x < vectorWidth; x += 8)
            {
                (Vector128<uint> aLo, Vector128<uint> aHi) = Vector128.Widen(Vector128.Create(rowA.Slice(x, 8)));
                (Vector128<uint> bLo, Vector128<uint> bHi) = Vector128.Widen(Vector128.Create(rowB.Slice(x, 8)));
                acc += Vector128.Abs(aLo.AsInt32() - bLo.AsInt32()).AsUInt32();
                acc += Vector128.Abs(aHi.AsInt32() - bHi.AsInt32()).AsUInt32();
            }
            for (; x < width; x++)
                sad += (uint)Math.Abs(rowA[x] - rowB[x]);
        }
        return sad + Vector128.Sum(acc);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static uint SadV256(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int width, int height)
    {
        if (width < 16)
            return SadV128(a, aStride, b, bStride, width, height);
        Vector256<uint> acc = Vector256<uint>.Zero;
        uint sad = 0;
        int vectorWidth = width & ~15;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            int x = 0;
            for (; x < vectorWidth; x += 16)
            {
                (Vector256<uint> aLo, Vector256<uint> aHi) = Vector256.Widen(Vector256.Create(rowA.Slice(x, 16)));
                (Vector256<uint> bLo, Vector256<uint> bHi) = Vector256.Widen(Vector256.Create(rowB.Slice(x, 16)));
                acc += Vector256.Abs(aLo.AsInt32() - bLo.AsInt32()).AsUInt32();
                acc += Vector256.Abs(aHi.AsInt32() - bHi.AsInt32()).AsUInt32();
            }
            for (; x < width; x++)
                sad += (uint)Math.Abs(rowA[x] - rowB[x]);
        }
        return sad + Vector256.Sum(acc);
    }

    // aom_satd: the absolute values' sum, wrapping in 32 bits.
    internal static int Satd(ReadOnlySpan<int> coeff) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => SatdV256(coeff),
            SimdWidth.V128 => SatdV128(coeff),
            _ => SatdScalar(coeff),
        };

    internal static int SatdScalar(ReadOnlySpan<int> coeff)
    {
        int satd = 0;
        foreach (int c in coeff)
            satd += c < 0 ? unchecked(-c) : c;
        return satd;
    }

    internal static int SatdV128(ReadOnlySpan<int> coeff)
    {
        Vector128<int> acc = Vector128<int>.Zero;
        int i = 0;
        for (; i + 4 <= coeff.Length; i += 4)
            acc += Vector128.Abs(Vector128.Create(coeff.Slice(i, 4)));
        return Vector128.Sum(acc) + SatdScalar(coeff[i..]);
    }

    internal static int SatdV256(ReadOnlySpan<int> coeff)
    {
        Vector256<int> acc = Vector256<int>.Zero;
        int i = 0;
        for (; i + 8 <= coeff.Length; i += 8)
            acc += Vector256.Abs(Vector256.Create(coeff.Slice(i, 8)));
        return Vector256.Sum(acc) + SatdV128(coeff[i..]);
    }

    // aom_satd_lp.
    internal static int Satd(ReadOnlySpan<short> coeff) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => SatdV256(coeff),
            SimdWidth.V128 => SatdV128(coeff),
            _ => SatdScalar(coeff),
        };

    internal static int SatdScalar(ReadOnlySpan<short> coeff)
    {
        int satd = 0;
        foreach (short c in coeff)
            satd += Math.Abs((int)c);
        return satd;
    }

    internal static int SatdV128(ReadOnlySpan<short> coeff)
    {
        Vector128<int> acc = Vector128<int>.Zero;
        int i = 0;
        for (; i + 8 <= coeff.Length; i += 8)
        {
            (Vector128<int> lo, Vector128<int> hi) = Vector128.Widen(Vector128.Create(coeff.Slice(i, 8)));
            acc += Vector128.Abs(lo) + Vector128.Abs(hi);
        }
        return Vector128.Sum(acc) + SatdScalar(coeff[i..]);
    }

    internal static int SatdV256(ReadOnlySpan<short> coeff)
    {
        Vector256<int> acc = Vector256<int>.Zero;
        int i = 0;
        for (; i + 16 <= coeff.Length; i += 16)
        {
            (Vector256<int> lo, Vector256<int> hi) = Vector256.Widen(Vector256.Create(coeff.Slice(i, 16)));
            acc += Vector256.Abs(lo) + Vector256.Abs(hi);
        }
        return Vector256.Sum(acc) + SatdV128(coeff[i..]);
    }

    // av1_block_error_lp: each 32-bit square, wrapping as libaom's does, summed in 64 bits.
    internal static long BlockErrorLp(ReadOnlySpan<short> coeff, ReadOnlySpan<short> dqcoeff) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => BlockErrorLpV256(coeff, dqcoeff),
            SimdWidth.V128 => BlockErrorLpV128(coeff, dqcoeff),
            _ => BlockErrorLpScalar(coeff, dqcoeff),
        };

    internal static long BlockErrorLpScalar(ReadOnlySpan<short> coeff, ReadOnlySpan<short> dqcoeff)
    {
        long error = 0;
        for (int i = 0; i < coeff.Length; i++)
        {
            int diff = coeff[i] - dqcoeff[i];
            error += diff * diff;
        }
        return error;
    }

    internal static long BlockErrorLpV128(ReadOnlySpan<short> coeff, ReadOnlySpan<short> dqcoeff)
    {
        Vector128<long> acc = Vector128<long>.Zero;
        int i = 0;
        for (; i + 8 <= coeff.Length; i += 8)
        {
            (Vector128<int> cLo, Vector128<int> cHi) = Vector128.Widen(Vector128.Create(coeff.Slice(i, 8)));
            (Vector128<int> dLo, Vector128<int> dHi) = Vector128.Widen(Vector128.Create(dqcoeff.Slice(i, 8)));
            Vector128<int> eLo = cLo - dLo;
            Vector128<int> eHi = cHi - dHi;
            (Vector128<long> s0, Vector128<long> s1) = Vector128.Widen(eLo * eLo);
            (Vector128<long> s2, Vector128<long> s3) = Vector128.Widen(eHi * eHi);
            acc += s0 + s1 + s2 + s3;
        }
        return Vector128.Sum(acc) + BlockErrorLpScalar(coeff[i..], dqcoeff[i..]);
    }

    internal static long BlockErrorLpV256(ReadOnlySpan<short> coeff, ReadOnlySpan<short> dqcoeff)
    {
        Vector256<long> acc = Vector256<long>.Zero;
        int i = 0;
        for (; i + 16 <= coeff.Length; i += 16)
        {
            (Vector256<int> cLo, Vector256<int> cHi) = Vector256.Widen(Vector256.Create(coeff.Slice(i, 16)));
            (Vector256<int> dLo, Vector256<int> dHi) = Vector256.Widen(Vector256.Create(dqcoeff.Slice(i, 16)));
            Vector256<int> eLo = cLo - dLo;
            Vector256<int> eHi = cHi - dHi;
            (Vector256<long> s0, Vector256<long> s1) = Vector256.Widen(eLo * eLo);
            (Vector256<long> s2, Vector256<long> s3) = Vector256.Widen(eHi * eHi);
            acc += s0 + s1 + s2 + s3;
        }
        return Vector256.Sum(acc) + BlockErrorLpV128(coeff[i..], dqcoeff[i..]);
    }

    // av1_block_error at 8 bits: the error's and the coefficients' 32-bit squares, wrapping, summed in 64 bits.
    internal static long BlockError8(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                return BlockError8V256(coeff, dqcoeff, out ssz);
            case SimdWidth.V128:
                return BlockError8V128(coeff, dqcoeff, out ssz);
            default:
                return BlockError8Scalar(coeff, dqcoeff, out ssz);
        }
    }

    internal static long BlockError8Scalar(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        long error = 0;
        long squares = 0;
        for (int i = 0; i < coeff.Length; i++)
        {
            int diff = unchecked(coeff[i] - dqcoeff[i]);
            error += unchecked(diff * diff);
            squares += unchecked(coeff[i] * coeff[i]);
        }
        ssz = squares;
        return error;
    }

    internal static long BlockError8V128(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        Vector128<long> error = Vector128<long>.Zero;
        Vector128<long> squares = Vector128<long>.Zero;
        int i = 0;
        for (; i + 4 <= coeff.Length; i += 4)
        {
            Vector128<int> c = Vector128.Create(coeff.Slice(i, 4));
            Vector128<int> e = c - Vector128.Create(dqcoeff.Slice(i, 4));
            (Vector128<long> e0, Vector128<long> e1) = Vector128.Widen(e * e);
            (Vector128<long> c0, Vector128<long> c1) = Vector128.Widen(c * c);
            error += e0 + e1;
            squares += c0 + c1;
        }
        long tail = BlockError8Scalar(coeff[i..], dqcoeff[i..], out long tailSsz);
        ssz = Vector128.Sum(squares) + tailSsz;
        return Vector128.Sum(error) + tail;
    }

    internal static long BlockError8V256(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        Vector256<long> error = Vector256<long>.Zero;
        Vector256<long> squares = Vector256<long>.Zero;
        int i = 0;
        for (; i + 8 <= coeff.Length; i += 8)
        {
            Vector256<int> c = Vector256.Create(coeff.Slice(i, 8));
            Vector256<int> e = c - Vector256.Create(dqcoeff.Slice(i, 8));
            (Vector256<long> e0, Vector256<long> e1) = Vector256.Widen(e * e);
            (Vector256<long> c0, Vector256<long> c1) = Vector256.Widen(c * c);
            error += e0 + e1;
            squares += c0 + c1;
        }
        long tail = BlockError8V128(coeff[i..], dqcoeff[i..], out long tailSsz);
        ssz = Vector256.Sum(squares) + tailSsz;
        return Vector256.Sum(error) + tail;
    }

    // av1_highbd_block_error's sums before its rounding: the 32-bit difference widened, its square and the
    // coefficients' squares in 64 bits.
    internal static long BlockErrorHigh(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                return BlockErrorHighV256(coeff, dqcoeff, out ssz);
            case SimdWidth.V128:
                return BlockErrorHighV128(coeff, dqcoeff, out ssz);
            default:
                return BlockErrorHighScalar(coeff, dqcoeff, out ssz);
        }
    }

    internal static long BlockErrorHighScalar(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        long error = 0;
        long squares = 0;
        for (int i = 0; i < coeff.Length; i++)
        {
            long diff = unchecked(coeff[i] - dqcoeff[i]);
            error += diff * diff;
            squares += (long)coeff[i] * coeff[i];
        }
        ssz = squares;
        return error;
    }

    internal static long BlockErrorHighV128(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        Vector128<long> error = Vector128<long>.Zero;
        Vector128<long> squares = Vector128<long>.Zero;
        int i = 0;
        for (; i + 4 <= coeff.Length; i += 4)
        {
            Vector128<int> c = Vector128.Create(coeff.Slice(i, 4));
            (Vector128<long> e0, Vector128<long> e1) = Vector128.Widen(c - Vector128.Create(dqcoeff.Slice(i, 4)));
            (Vector128<long> c0, Vector128<long> c1) = Vector128.Widen(c);
            error += e0 * e0 + e1 * e1;
            squares += c0 * c0 + c1 * c1;
        }
        long tail = BlockErrorHighScalar(coeff[i..], dqcoeff[i..], out long tailSsz);
        ssz = Vector128.Sum(squares) + tailSsz;
        return Vector128.Sum(error) + tail;
    }

    internal static long BlockErrorHighV256(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, out long ssz)
    {
        Vector256<long> error = Vector256<long>.Zero;
        Vector256<long> squares = Vector256<long>.Zero;
        int i = 0;
        for (; i + 8 <= coeff.Length; i += 8)
        {
            Vector256<int> c = Vector256.Create(coeff.Slice(i, 8));
            (Vector256<long> e0, Vector256<long> e1) = Vector256.Widen(c - Vector256.Create(dqcoeff.Slice(i, 8)));
            (Vector256<long> c0, Vector256<long> c1) = Vector256.Widen(c);
            error += e0 * e0 + e1 * e1;
            squares += c0 * c0 + c1 * c1;
        }
        long tail = BlockErrorHighV128(coeff[i..], dqcoeff[i..], out long tailSsz);
        ssz = Vector256.Sum(squares) + tailSsz;
        return Vector256.Sum(error) + tail;
    }

    // The last stage of aom_hadamard_16x16 and _32x32: the four quarters combined, the first sums shifted right.
    internal static void Combine(Span<int> coeff, int quarter, int shift)
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                CombineV256(coeff, quarter, shift);
                break;
            case SimdWidth.V128:
                CombineV128(coeff, quarter, shift);
                break;
            default:
                CombineScalar(coeff, quarter, shift, 0);
                break;
        }
    }

    internal static void CombineScalar(Span<int> coeff, int quarter, int shift, int start)
    {
        for (int idx = start; idx < quarter; idx++)
        {
            int a0 = coeff[idx];
            int a1 = coeff[idx + quarter];
            int a2 = coeff[idx + 2 * quarter];
            int a3 = coeff[idx + 3 * quarter];
            int b0 = (a0 + a1) >> shift;
            int b1 = (a0 - a1) >> shift;
            int b2 = (a2 + a3) >> shift;
            int b3 = (a2 - a3) >> shift;
            coeff[idx] = b0 + b2;
            coeff[idx + quarter] = b1 + b3;
            coeff[idx + 2 * quarter] = b0 - b2;
            coeff[idx + 3 * quarter] = b1 - b3;
        }
    }

    internal static void CombineV128(Span<int> coeff, int quarter, int shift)
    {
        int idx = 0;
        for (; idx + 4 <= quarter; idx += 4)
        {
            Vector128<int> a0 = Vector128.Create((ReadOnlySpan<int>)coeff.Slice(idx, 4));
            Vector128<int> a1 = Vector128.Create((ReadOnlySpan<int>)coeff.Slice(idx + quarter, 4));
            Vector128<int> a2 = Vector128.Create((ReadOnlySpan<int>)coeff.Slice(idx + 2 * quarter, 4));
            Vector128<int> a3 = Vector128.Create((ReadOnlySpan<int>)coeff.Slice(idx + 3 * quarter, 4));
            Vector128<int> b0 = Vector128.ShiftRightArithmetic(a0 + a1, shift);
            Vector128<int> b1 = Vector128.ShiftRightArithmetic(a0 - a1, shift);
            Vector128<int> b2 = Vector128.ShiftRightArithmetic(a2 + a3, shift);
            Vector128<int> b3 = Vector128.ShiftRightArithmetic(a2 - a3, shift);
            (b0 + b2).CopyTo(coeff[idx..]);
            (b1 + b3).CopyTo(coeff[(idx + quarter)..]);
            (b0 - b2).CopyTo(coeff[(idx + 2 * quarter)..]);
            (b1 - b3).CopyTo(coeff[(idx + 3 * quarter)..]);
        }
        CombineScalar(coeff, quarter, shift, idx);
    }

    internal static void CombineV256(Span<int> coeff, int quarter, int shift)
    {
        int idx = 0;
        for (; idx + 8 <= quarter; idx += 8)
        {
            Vector256<int> a0 = Vector256.Create((ReadOnlySpan<int>)coeff.Slice(idx, 8));
            Vector256<int> a1 = Vector256.Create((ReadOnlySpan<int>)coeff.Slice(idx + quarter, 8));
            Vector256<int> a2 = Vector256.Create((ReadOnlySpan<int>)coeff.Slice(idx + 2 * quarter, 8));
            Vector256<int> a3 = Vector256.Create((ReadOnlySpan<int>)coeff.Slice(idx + 3 * quarter, 8));
            Vector256<int> b0 = Vector256.ShiftRightArithmetic(a0 + a1, shift);
            Vector256<int> b1 = Vector256.ShiftRightArithmetic(a0 - a1, shift);
            Vector256<int> b2 = Vector256.ShiftRightArithmetic(a2 + a3, shift);
            Vector256<int> b3 = Vector256.ShiftRightArithmetic(a2 - a3, shift);
            (b0 + b2).CopyTo(coeff[idx..]);
            (b1 + b3).CopyTo(coeff[(idx + quarter)..]);
            (b0 - b2).CopyTo(coeff[(idx + 2 * quarter)..]);
            (b1 - b3).CopyTo(coeff[(idx + 3 * quarter)..]);
        }
        CombineScalar(coeff, quarter, shift, idx);
    }

    // aom_subtract_block over two planes of one stride: source - prediction, row by row.
    internal static void Residual(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> prediction,
        int stride,
        int width,
        int height,
        Span<short> residual
    )
    {
        bool vectors = Av1Simd.Width != SimdWidth.Scalar;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> a = source.Slice(y * stride, width);
            ReadOnlySpan<ushort> b = prediction.Slice(y * stride, width);
            Span<short> row = residual.Slice(y * width, width);
            int x = vectors ? ResidualV128(a, b, row) : 0;
            for (; x < width; x++)
                row[x] = (short)(a[x] - b[x]);
        }
    }

    private static int ResidualV128(ReadOnlySpan<ushort> a, ReadOnlySpan<ushort> b, Span<short> row)
    {
        int x = 0;
        for (; x + 8 <= row.Length; x += 8)
            (Vector128.Create(a.Slice(x, 8)) - Vector128.Create(b.Slice(x, 8))).AsInt16().CopyTo(row.Slice(x, 8));
        return x;
    }

    // aom_hadamard_8x8: the butterflies down the columns, then down those of the transpose, in wrapping 16 bits.
    [SkipLocalsInit]
    internal static void Hadamard8x8V128(ReadOnlySpan<short> diff, int stride, Span<int> coeff)
    {
        Span<Vector128<short>> rows = stackalloc Vector128<short>[8];
        for (int i = 0; i < 8; i++)
            rows[i] = Vector128.Create(diff.Slice(i * stride, 8));
        HadamardColumns(rows);
        Turn8x8(rows);
        HadamardColumns(rows);
        for (int i = 0; i < 8; i++)
        {
            (Vector128<int> low, Vector128<int> high) = Vector128.Widen(rows[i]);
            low.CopyTo(coeff.Slice(i * 8, 4));
            high.CopyTo(coeff.Slice((i * 8) + 4, 4));
        }
    }

    private static void HadamardColumns(Span<Vector128<short>> s)
    {
        s = s[..8];
        (Vector128<short> b0, Vector128<short> b1) = (s[0] + s[1], s[0] - s[1]);
        (Vector128<short> b2, Vector128<short> b3) = (s[2] + s[3], s[2] - s[3]);
        (Vector128<short> b4, Vector128<short> b5) = (s[4] + s[5], s[4] - s[5]);
        (Vector128<short> b6, Vector128<short> b7) = (s[6] + s[7], s[6] - s[7]);
        (Vector128<short> c0, Vector128<short> c2) = (b0 + b2, b0 - b2);
        (Vector128<short> c1, Vector128<short> c3) = (b1 + b3, b1 - b3);
        (Vector128<short> c4, Vector128<short> c6) = (b4 + b6, b4 - b6);
        (Vector128<short> c5, Vector128<short> c7) = (b5 + b7, b5 - b7);
        (s[0], s[2]) = (c0 + c4, c0 - c4);
        (s[7], s[6]) = (c1 + c5, c1 - c5);
        (s[3], s[1]) = (c2 + c6, c2 - c6);
        (s[4], s[5]) = (c3 + c7, c3 - c7);
    }

    private static void Turn8x8(Span<Vector128<short>> s)
    {
        s = s[..8];
        // Three rounds of zipping each row with the one four below it.
        for (int round = 0; round < 3; round++)
        {
            (Vector128<short> a0, Vector128<short> a1) = (SimdOps.ZipLower(s[0], s[4]), SimdOps.ZipUpper(s[0], s[4]));
            (Vector128<short> a2, Vector128<short> a3) = (SimdOps.ZipLower(s[1], s[5]), SimdOps.ZipUpper(s[1], s[5]));
            (Vector128<short> a4, Vector128<short> a5) = (SimdOps.ZipLower(s[2], s[6]), SimdOps.ZipUpper(s[2], s[6]));
            (Vector128<short> a6, Vector128<short> a7) = (SimdOps.ZipLower(s[3], s[7]), SimdOps.ZipUpper(s[3], s[7]));
            (s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7]) = (a0, a1, a2, a3, a4, a5, a6, a7);
        }
    }
}
