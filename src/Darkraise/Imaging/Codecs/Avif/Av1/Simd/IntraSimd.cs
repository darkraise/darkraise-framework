// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/intrapred.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// The smooth and Paeth predictors (highbd_smooth*_predictor, highbd_paeth_predictor) over a block whose sides are
// powers of two from 4 to 64. The vector paths keep the scalar path's 32-bit sums, 8 columns at a time at 128 bits and
// 16 at 256 (a narrower block takes the next narrower path).
internal static class IntraSimd
{
    internal static void Smooth(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        ReadOnlySpan<byte> weightsW,
        ReadOnlySpan<byte> weightsH
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                SmoothV256(plane, offset, stride, w, h, above, left, weightsW, weightsH);
                break;
            case SimdWidth.V128:
                SmoothV128(plane, offset, stride, w, h, above, left, weightsW, weightsH);
                break;
            default:
                SmoothScalar(plane, offset, stride, w, h, above, left, weightsW, weightsH);
                break;
        }
    }

    internal static void SmoothScalar(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        ReadOnlySpan<byte> weightsW,
        ReadOnlySpan<byte> weightsH
    )
    {
        int below = left[h - 1];
        int right = above[w - 1];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int pred =
                    weightsH[r] * above[c] + (256 - weightsH[r]) * below + weightsW[c] * left[r] + (256 - weightsW[c]) * right;
                plane[offset + r * stride + c] = (ushort)((pred + 256) >> 9);
            }
        }
    }

    // wW·l + (256 − wW)·right is wW·(l − right) + 256·right: the same integer.
    internal static void SmoothV128(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        ReadOnlySpan<byte> weightsW,
        ReadOnlySpan<byte> weightsH
    )
    {
        if (w < 8)
        {
            SmoothScalar(plane, offset, stride, w, h, above, left, weightsW, weightsH);
            return;
        }
        int below = left[h - 1];
        int right = above[w - 1];
        Span<int> a = stackalloc int[w];
        Span<int> ww = stackalloc int[w];
        for (int c = 0; c < w; c++)
        {
            a[c] = above[c];
            ww[c] = weightsW[c];
        }
        for (int r = 0; r < h; r++)
        {
            int wh = weightsH[r];
            var rowWeight = Vector128.Create(wh);
            var rowConstant = Vector128.Create((256 - wh) * below + 256 * right + 256);
            var leftDelta = Vector128.Create(left[r] - right);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 8)
            {
                Vector128<int> lo =
                    rowWeight * Vector128.Create((ReadOnlySpan<int>)a.Slice(c, 4))
                    + Vector128.Create((ReadOnlySpan<int>)ww.Slice(c, 4)) * leftDelta
                    + rowConstant;
                Vector128<int> hi =
                    rowWeight * Vector128.Create((ReadOnlySpan<int>)a.Slice(c + 4, 4))
                    + Vector128.Create((ReadOnlySpan<int>)ww.Slice(c + 4, 4)) * leftDelta
                    + rowConstant;
                Vector128
                    .Narrow(Vector128.ShiftRightArithmetic(lo, 9).AsUInt32(), Vector128.ShiftRightArithmetic(hi, 9).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    internal static void SmoothV256(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        ReadOnlySpan<byte> weightsW,
        ReadOnlySpan<byte> weightsH
    )
    {
        if (w < 16)
        {
            SmoothV128(plane, offset, stride, w, h, above, left, weightsW, weightsH);
            return;
        }
        int below = left[h - 1];
        int right = above[w - 1];
        Span<int> a = stackalloc int[w];
        Span<int> ww = stackalloc int[w];
        for (int c = 0; c < w; c++)
        {
            a[c] = above[c];
            ww[c] = weightsW[c];
        }
        for (int r = 0; r < h; r++)
        {
            int wh = weightsH[r];
            var rowWeight = Vector256.Create(wh);
            var rowConstant = Vector256.Create((256 - wh) * below + 256 * right + 256);
            var leftDelta = Vector256.Create(left[r] - right);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 16)
            {
                Vector256<int> lo =
                    rowWeight * Vector256.Create((ReadOnlySpan<int>)a.Slice(c, 8))
                    + Vector256.Create((ReadOnlySpan<int>)ww.Slice(c, 8)) * leftDelta
                    + rowConstant;
                Vector256<int> hi =
                    rowWeight * Vector256.Create((ReadOnlySpan<int>)a.Slice(c + 8, 8))
                    + Vector256.Create((ReadOnlySpan<int>)ww.Slice(c + 8, 8)) * leftDelta
                    + rowConstant;
                Vector256
                    .Narrow(Vector256.ShiftRightArithmetic(lo, 9).AsUInt32(), Vector256.ShiftRightArithmetic(hi, 9).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    // SmoothV: weights per row over the above row and the bottom-left sample.
    internal static void SmoothV(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        int below,
        ReadOnlySpan<byte> weightsH
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                SmoothVV256(plane, offset, stride, w, h, above, below, weightsH);
                break;
            case SimdWidth.V128:
                SmoothVV128(plane, offset, stride, w, h, above, below, weightsH);
                break;
            default:
                SmoothVScalar(plane, offset, stride, w, h, above, below, weightsH);
                break;
        }
    }

    internal static void SmoothVScalar(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        int below,
        ReadOnlySpan<byte> weightsH
    )
    {
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                plane[offset + r * stride + c] = (ushort)((weightsH[r] * above[c] + (256 - weightsH[r]) * below + 128) >> 8);
        }
    }

    internal static void SmoothVV128(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        int below,
        ReadOnlySpan<byte> weightsH
    )
    {
        if (w < 8)
        {
            SmoothVScalar(plane, offset, stride, w, h, above, below, weightsH);
            return;
        }
        for (int r = 0; r < h; r++)
        {
            var weight = Vector128.Create((int)weightsH[r]);
            var constant = Vector128.Create((256 - weightsH[r]) * below + 128);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 8)
            {
                (Vector128<uint> lo, Vector128<uint> hi) = Vector128.Widen(Vector128.Create(above.Slice(c, 8)));
                Vector128<int> pl = weight * lo.AsInt32() + constant;
                Vector128<int> ph = weight * hi.AsInt32() + constant;
                Vector128
                    .Narrow(Vector128.ShiftRightArithmetic(pl, 8).AsUInt32(), Vector128.ShiftRightArithmetic(ph, 8).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    internal static void SmoothVV256(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        int below,
        ReadOnlySpan<byte> weightsH
    )
    {
        if (w < 16)
        {
            SmoothVV128(plane, offset, stride, w, h, above, below, weightsH);
            return;
        }
        for (int r = 0; r < h; r++)
        {
            var weight = Vector256.Create((int)weightsH[r]);
            var constant = Vector256.Create((256 - weightsH[r]) * below + 128);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 16)
            {
                (Vector256<uint> lo, Vector256<uint> hi) = Vector256.Widen(Vector256.Create(above.Slice(c, 16)));
                Vector256<int> pl = weight * lo.AsInt32() + constant;
                Vector256<int> ph = weight * hi.AsInt32() + constant;
                Vector256
                    .Narrow(Vector256.ShiftRightArithmetic(pl, 8).AsUInt32(), Vector256.ShiftRightArithmetic(ph, 8).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    // SmoothH: weights per column over each row's left sample and the top-right sample.
    internal static void SmoothH(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> left,
        int right,
        ReadOnlySpan<byte> weightsW
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                SmoothHV256(plane, offset, stride, w, h, left, right, weightsW);
                break;
            case SimdWidth.V128:
                SmoothHV128(plane, offset, stride, w, h, left, right, weightsW);
                break;
            default:
                SmoothHScalar(plane, offset, stride, w, h, left, right, weightsW);
                break;
        }
    }

    internal static void SmoothHScalar(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> left,
        int right,
        ReadOnlySpan<byte> weightsW
    )
    {
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                plane[offset + r * stride + c] = (ushort)((weightsW[c] * left[r] + (256 - weightsW[c]) * right + 128) >> 8);
        }
    }

    // wW·l + (256 − wW)·right + 128 is wW·(l − right) + 256·right + 128.
    internal static void SmoothHV128(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> left,
        int right,
        ReadOnlySpan<byte> weightsW
    )
    {
        if (w < 8)
        {
            SmoothHScalar(plane, offset, stride, w, h, left, right, weightsW);
            return;
        }
        Span<int> ww = stackalloc int[w];
        for (int c = 0; c < w; c++)
            ww[c] = weightsW[c];
        var constant = Vector128.Create(256 * right + 128);
        for (int r = 0; r < h; r++)
        {
            var delta = Vector128.Create(left[r] - right);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 8)
            {
                Vector128<int> pl = Vector128.Create((ReadOnlySpan<int>)ww.Slice(c, 4)) * delta + constant;
                Vector128<int> ph = Vector128.Create((ReadOnlySpan<int>)ww.Slice(c + 4, 4)) * delta + constant;
                Vector128
                    .Narrow(Vector128.ShiftRightArithmetic(pl, 8).AsUInt32(), Vector128.ShiftRightArithmetic(ph, 8).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    internal static void SmoothHV256(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> left,
        int right,
        ReadOnlySpan<byte> weightsW
    )
    {
        if (w < 16)
        {
            SmoothHV128(plane, offset, stride, w, h, left, right, weightsW);
            return;
        }
        Span<int> ww = stackalloc int[w];
        for (int c = 0; c < w; c++)
            ww[c] = weightsW[c];
        var constant = Vector256.Create(256 * right + 128);
        for (int r = 0; r < h; r++)
        {
            var delta = Vector256.Create(left[r] - right);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 16)
            {
                Vector256<int> pl = Vector256.Create((ReadOnlySpan<int>)ww.Slice(c, 8)) * delta + constant;
                Vector256<int> ph = Vector256.Create((ReadOnlySpan<int>)ww.Slice(c + 8, 8)) * delta + constant;
                Vector256
                    .Narrow(Vector256.ShiftRightArithmetic(pl, 8).AsUInt32(), Vector256.ShiftRightArithmetic(ph, 8).AsUInt32())
                    .CopyTo(row[c..]);
            }
        }
    }

    internal static void Paeth(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int topLeft,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                PaethV256(plane, offset, stride, w, h, topLeft, above, left);
                break;
            case SimdWidth.V128:
                PaethV128(plane, offset, stride, w, h, topLeft, above, left);
                break;
            default:
                PaethScalar(plane, offset, stride, w, h, topLeft, above, left);
                break;
        }
    }

    internal static void PaethScalar(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int topLeft,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int top = above[c];
                int baseValue = top + left[r] - topLeft;
                int pLeft = Math.Abs(baseValue - left[r]);
                int pTop = Math.Abs(baseValue - top);
                int pTopLeft = Math.Abs(baseValue - topLeft);
                plane[offset + r * stride + c] = (ushort)(
                    pLeft <= pTop && pLeft <= pTopLeft ? left[r]
                    : pTop <= pTopLeft ? top
                    : topLeft
                );
            }
        }
    }

    // The samples are at most 12 bits, so 16-bit lanes hold every difference and its absolute value.
    internal static void PaethV128(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int topLeft,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        if (w < 8)
        {
            PaethScalar(plane, offset, stride, w, h, topLeft, above, left);
            return;
        }
        var corner = Vector128.Create((short)topLeft);
        for (int r = 0; r < h; r++)
        {
            var l = Vector128.Create((short)left[r]);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 8)
            {
                Vector128<short> top = Vector128.Create(above.Slice(c, 8)).AsInt16();
                Vector128<short> baseValue = top + l - corner;
                Vector128<short> pLeft = Vector128.Abs(baseValue - l);
                Vector128<short> pTop = Vector128.Abs(baseValue - top);
                Vector128<short> pTopLeft = Vector128.Abs(baseValue - corner);
                Vector128<short> takeLeft = Vector128.LessThanOrEqual(pLeft, pTop) & Vector128.LessThanOrEqual(pLeft, pTopLeft);
                Vector128<short> takeTop = Vector128.LessThanOrEqual(pTop, pTopLeft);
                Vector128
                    .ConditionalSelect(takeLeft, l, Vector128.ConditionalSelect(takeTop, top, corner))
                    .AsUInt16()
                    .CopyTo(row[c..]);
            }
        }
    }

    internal static void PaethV256(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int topLeft,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        if (w < 16)
        {
            PaethV128(plane, offset, stride, w, h, topLeft, above, left);
            return;
        }
        var corner = Vector256.Create((short)topLeft);
        for (int r = 0; r < h; r++)
        {
            var l = Vector256.Create((short)left[r]);
            Span<ushort> row = plane.Slice(offset + r * stride, w);
            for (int c = 0; c < w; c += 16)
            {
                Vector256<short> top = Vector256.Create(above.Slice(c, 16)).AsInt16();
                Vector256<short> baseValue = top + l - corner;
                Vector256<short> pLeft = Vector256.Abs(baseValue - l);
                Vector256<short> pTop = Vector256.Abs(baseValue - top);
                Vector256<short> pTopLeft = Vector256.Abs(baseValue - corner);
                Vector256<short> takeLeft = Vector256.LessThanOrEqual(pLeft, pTop) & Vector256.LessThanOrEqual(pLeft, pTopLeft);
                Vector256<short> takeTop = Vector256.LessThanOrEqual(pTop, pTopLeft);
                Vector256
                    .ConditionalSelect(takeLeft, l, Vector256.ConditionalSelect(takeTop, top, corner))
                    .AsUInt16()
                    .CopyTo(row[c..]);
            }
        }
    }

    // The directional predictors' two-tap step over consecutive edge samples (highbd_dr_prediction_z1/z2/z3 where the
    // edge is not upsampled): dest[c] = (edge[start + c]·(32 − shift) + edge[start + c + 1]·shift + 16) >> 5. A sample
    // is at most 12 bits, so the 32-bit sums are exact; it reads edge[start .. start + dest.Length].
    internal static void Interpolate(ReadOnlySpan<ushort> edge, int start, int shift, Span<ushort> dest)
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                InterpolateV256(edge, start, shift, dest);
                break;
            case SimdWidth.V128:
                InterpolateV128(edge, start, shift, dest);
                break;
            default:
                InterpolateScalar(edge, start, shift, dest);
                break;
        }
    }

    internal static void InterpolateScalar(ReadOnlySpan<ushort> edge, int start, int shift, Span<ushort> dest)
    {
        for (int c = 0; c < dest.Length; c++)
            dest[c] = (ushort)((edge[start + c] * (32 - shift) + edge[start + c + 1] * shift + 16) >> 5);
    }

    internal static void InterpolateV128(ReadOnlySpan<ushort> edge, int start, int shift, Span<ushort> dest)
    {
        Vector128<int> near = Vector128.Create(32 - shift);
        Vector128<int> far = Vector128.Create(shift);
        Vector128<int> round = Vector128.Create(16);
        int c = 0;
        for (; c + 8 <= dest.Length; c += 8)
        {
            (Vector128<int> a0, Vector128<int> a1) = Widen(Vector128.Create(edge.Slice(start + c, 8)));
            (Vector128<int> b0, Vector128<int> b1) = Widen(Vector128.Create(edge.Slice(start + c + 1, 8)));
            Vector128<int> lo = Vector128.ShiftRightArithmetic(a0 * near + b0 * far + round, 5);
            Vector128<int> hi = Vector128.ShiftRightArithmetic(a1 * near + b1 * far + round, 5);
            Vector128.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(dest[c..]);
        }
        InterpolateScalar(edge, start + c, shift, dest[c..]);
    }

    internal static void InterpolateV256(ReadOnlySpan<ushort> edge, int start, int shift, Span<ushort> dest)
    {
        Vector256<int> near = Vector256.Create(32 - shift);
        Vector256<int> far = Vector256.Create(shift);
        Vector256<int> round = Vector256.Create(16);
        int c = 0;
        for (; c + 16 <= dest.Length; c += 16)
        {
            (Vector256<uint> a0, Vector256<uint> a1) = Vector256.Widen(Vector256.Create(edge.Slice(start + c, 16)));
            (Vector256<uint> b0, Vector256<uint> b1) = Vector256.Widen(Vector256.Create(edge.Slice(start + c + 1, 16)));
            Vector256<int> lo = Vector256.ShiftRightArithmetic(a0.AsInt32() * near + b0.AsInt32() * far + round, 5);
            Vector256<int> hi = Vector256.ShiftRightArithmetic(a1.AsInt32() * near + b1.AsInt32() * far + round, 5);
            Vector256.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(dest[c..]);
        }
        InterpolateV128(edge, start + c, shift, dest[c..]);
    }

    private static (Vector128<int> Low, Vector128<int> High) Widen(Vector128<ushort> values)
    {
        (Vector128<uint> low, Vector128<uint> high) = Vector128.Widen(values);
        return (low.AsInt32(), high.AsInt32());
    }
}
