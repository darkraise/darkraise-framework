// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComPrediction.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// Planar prediction (xPredIntraPlanar) and the interpolation of angular prediction (xPredIntraAng's inner loop). The
// vector paths keep the scalar path's 32-bit sums, 8 samples at a time at 128 bits and 16 at 256; a narrower block
// takes the next narrower path, so a 4x4 block is always scalar.
internal static class HevcIntraSimd
{
    // 8.4.4.2.5 from a reference line in HevcIntraReferences' layout: p[-1][y] at line[2n - 1 - y], p[x][-1] at
    // line[2n + 1 + x].
    internal static void Planar(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size)
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                PlanarV256(line, target, stride, log2Size);
                break;
            case SimdWidth.V128:
                PlanarV128(line, target, stride, log2Size);
                break;
            default:
                PlanarScalar(line, target, stride, log2Size);
                break;
        }
    }

    internal static void PlanarScalar(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size)
    {
        int size = 1 << log2Size;
        int topRight = line[(3 * size) + 1];
        int bottomLeft = line[size - 1];
        for (int y = 0; y < size; y++)
        {
            int left = line[(2 * size) - 1 - y];
            Span<ushort> row = target.Slice(y * stride, size);
            for (int x = 0; x < size; x++)
            {
                int value =
                    ((size - 1 - x) * left)
                    + ((x + 1) * topRight)
                    + ((size - 1 - y) * line[(2 * size) + 1 + x])
                    + ((y + 1) * bottomLeft)
                    + size;
                row[x] = (ushort)(value >> (log2Size + 1));
            }
        }
    }

    // (n - 1 - x) * left + (x + 1) * topRight is n * left + (x + 1) * (topRight - left): the same integer.
    internal static void PlanarV128(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size)
    {
        int size = 1 << log2Size;
        if (size < 8)
        {
            PlanarScalar(line, target, stride, log2Size);
            return;
        }

        int topRight = line[(3 * size) + 1];
        int bottomLeft = line[size - 1];
        Span<int> above = stackalloc int[size];
        Span<int> steps = stackalloc int[size];
        for (int x = 0; x < size; x++)
        {
            above[x] = line[(2 * size) + 1 + x];
            steps[x] = x + 1;
        }

        int shift = log2Size + 1;
        for (int y = 0; y < size; y++)
        {
            int left = line[(2 * size) - 1 - y];
            var slope = Vector128.Create(topRight - left);
            var weight = Vector128.Create(size - 1 - y);
            var constant = Vector128.Create((size * left) + ((y + 1) * bottomLeft) + size);
            Span<ushort> row = target.Slice(y * stride, size);
            for (int x = 0; x < size; x += 8)
            {
                Vector128<int> lo =
                    (Vector128.Create((ReadOnlySpan<int>)steps.Slice(x, 4)) * slope)
                    + (Vector128.Create((ReadOnlySpan<int>)above.Slice(x, 4)) * weight)
                    + constant;
                Vector128<int> hi =
                    (Vector128.Create((ReadOnlySpan<int>)steps.Slice(x + 4, 4)) * slope)
                    + (Vector128.Create((ReadOnlySpan<int>)above.Slice(x + 4, 4)) * weight)
                    + constant;
                Vector128
                    .Narrow(Vector128.ShiftRightLogical(lo, shift).AsUInt32(), Vector128.ShiftRightLogical(hi, shift).AsUInt32())
                    .CopyTo(row[x..]);
            }
        }
    }

    internal static void PlanarV256(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size)
    {
        int size = 1 << log2Size;
        if (size < 16)
        {
            PlanarV128(line, target, stride, log2Size);
            return;
        }

        int topRight = line[(3 * size) + 1];
        int bottomLeft = line[size - 1];
        Span<int> above = stackalloc int[size];
        Span<int> steps = stackalloc int[size];
        for (int x = 0; x < size; x++)
        {
            above[x] = line[(2 * size) + 1 + x];
            steps[x] = x + 1;
        }

        int shift = log2Size + 1;
        for (int y = 0; y < size; y++)
        {
            int left = line[(2 * size) - 1 - y];
            var slope = Vector256.Create(topRight - left);
            var weight = Vector256.Create(size - 1 - y);
            var constant = Vector256.Create((size * left) + ((y + 1) * bottomLeft) + size);
            Span<ushort> row = target.Slice(y * stride, size);
            for (int x = 0; x < size; x += 16)
            {
                Vector256<int> lo =
                    (Vector256.Create((ReadOnlySpan<int>)steps.Slice(x, 8)) * slope)
                    + (Vector256.Create((ReadOnlySpan<int>)above.Slice(x, 8)) * weight)
                    + constant;
                Vector256<int> hi =
                    (Vector256.Create((ReadOnlySpan<int>)steps.Slice(x + 8, 8)) * slope)
                    + (Vector256.Create((ReadOnlySpan<int>)above.Slice(x + 8, 8)) * weight)
                    + constant;
                Vector256
                    .Narrow(Vector256.ShiftRightLogical(lo, shift).AsUInt32(), Vector256.ShiftRightLogical(hi, shift).AsUInt32())
                    .CopyTo(row[x..]);
            }
        }
    }

    // 8.4.4.2.6's rows for a vertical mode: main[m + n] is ref[m], m from -n to 2n; row j at target[j * stride]. A
    // horizontal mode's caller passes its column reference and transposes the rows.
    internal static void Angular(ReadOnlySpan<int> main, Span<ushort> target, int stride, int size, int angle)
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                AngularV256(main, target, stride, size, angle);
                break;
            case SimdWidth.V128:
                AngularV128(main, target, stride, size, angle);
                break;
            default:
                AngularScalar(main, target, stride, size, angle);
                break;
        }
    }

    internal static void AngularScalar(ReadOnlySpan<int> main, Span<ushort> target, int stride, int size, int angle)
    {
        for (int j = 0; j < size; j++)
        {
            int position = (j + 1) * angle;
            int start = (position >> 5) + 1 + size;
            int fraction = position & 31;
            Span<ushort> row = target.Slice(j * stride, size);
            for (int i = 0; i < size; i++)
            {
                int at = start + i;
                row[i] = (ushort)(
                    fraction == 0 ? main[at] : (((32 - fraction) * main[at]) + (fraction * main[at + 1]) + 16) >> 5
                );
            }
        }
    }

    // A whole-sample row is copied: main[at + 1] lies past the reference for the last row of mode 2 or 34.
    internal static void AngularV128(ReadOnlySpan<int> main, Span<ushort> target, int stride, int size, int angle)
    {
        if (size < 8)
        {
            AngularScalar(main, target, stride, size, angle);
            return;
        }

        var round = Vector128.Create(16);
        for (int j = 0; j < size; j++)
        {
            int position = (j + 1) * angle;
            int start = (position >> 5) + 1 + size;
            int fraction = position & 31;
            var near = Vector128.Create(32 - fraction);
            var far = Vector128.Create(fraction);
            Span<ushort> row = target.Slice(j * stride, size);
            for (int i = 0; i < size; i += 8)
            {
                ReadOnlySpan<int> at = main.Slice(start + i);
                Vector128<int> lo = Vector128.Create(at[..4]);
                Vector128<int> hi = Vector128.Create(at.Slice(4, 4));
                if (fraction != 0)
                {
                    lo = Vector128.ShiftRightArithmetic((near * lo) + (far * Vector128.Create(at.Slice(1, 4))) + round, 5);
                    hi = Vector128.ShiftRightArithmetic((near * hi) + (far * Vector128.Create(at.Slice(5, 4))) + round, 5);
                }

                Vector128.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(row[i..]);
            }
        }
    }

    internal static void AngularV256(ReadOnlySpan<int> main, Span<ushort> target, int stride, int size, int angle)
    {
        if (size < 16)
        {
            AngularV128(main, target, stride, size, angle);
            return;
        }

        var round = Vector256.Create(16);
        for (int j = 0; j < size; j++)
        {
            int position = (j + 1) * angle;
            int start = (position >> 5) + 1 + size;
            int fraction = position & 31;
            var near = Vector256.Create(32 - fraction);
            var far = Vector256.Create(fraction);
            Span<ushort> row = target.Slice(j * stride, size);
            for (int i = 0; i < size; i += 16)
            {
                ReadOnlySpan<int> at = main.Slice(start + i);
                Vector256<int> lo = Vector256.Create(at[..8]);
                Vector256<int> hi = Vector256.Create(at.Slice(8, 8));
                if (fraction != 0)
                {
                    lo = Vector256.ShiftRightArithmetic((near * lo) + (far * Vector256.Create(at.Slice(1, 8))) + round, 5);
                    hi = Vector256.ShiftRightArithmetic((near * hi) + (far * Vector256.Create(at.Slice(9, 8))) + round, 5);
                }

                Vector256.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(row[i..]);
            }
        }
    }
}
