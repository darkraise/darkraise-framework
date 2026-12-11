// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/reconintra.c, av1/common/reconintra.h, aom_dsp/intrapred.c, aom_dsp/intrapred_common.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Intra;

// PREDICTION_MODE's intra modes, in libaom's order.
internal enum PredictionMode
{
    Dc,
    V,
    H,
    D45,
    D135,
    D113,
    D157,
    D203,
    D67,
    Smooth,
    SmoothV,
    SmoothH,
    Paeth,
}

// The intra predictors of libaom's high-bit-depth path at every depth (8-bit samples predict alike through it):
// highbd_build_non_directional_intra_predictors and highbd_build_directional_and_filter_intra_predictors with their
// edge preparation, the DC, V, H, SMOOTH, SMOOTH_V, SMOOTH_H and PAETH predictors and the three directional zones.
internal static class IntraPredictor
{
    internal const int AngleStep = 3;
    internal const int MaxAngleDelta = 3;

    // NUM_INTRA_NEIGHBOUR_PIXELS, and the offset of above_row and left_col in their buffers.
    private const int NeighbourPixels = 64 * 2 + 32;
    private const int EdgeStart = 16;

    private static ReadOnlySpan<byte> ModeToAngle => [0, 90, 180, 45, 135, 113, 157, 203, 67, 0, 0, 0, 0];

    // dr_intra_derivative, by angle.
    // csharpier-ignore-start
    private static ReadOnlySpan<short> Derivative =>
    [
        0, 0, 0, 1023, 0, 0, 547, 0, 0, 372, 0, 0, 0, 0, 273, 0, 0, 215, 0, 0, 178, 0, 0, 151, 0, 0, 132, 0, 0, 116, 0, 0,
        102, 0, 0, 0, 90, 0, 0, 80, 0, 0, 71, 0, 0, 64, 0, 0, 57, 0, 0, 51, 0, 0, 45, 0, 0, 0, 40, 0, 0, 35, 0, 0, 31, 0,
        0, 27, 0, 0, 23, 0, 0, 19, 0, 0, 15, 0, 0, 0, 0, 11, 0, 0, 7, 0, 0, 3, 0, 0,
    ];

    // smooth_weights: the weights of each side length n from offset n - 4.
    private static ReadOnlySpan<byte> SmoothWeights =>
    [
        255, 149, 85, 64,
        255, 197, 146, 105, 73, 50, 37, 32,
        255, 225, 196, 170, 145, 123, 102, 84, 68, 54, 43, 33, 26, 20, 17, 16,
        255, 240, 225, 210, 196, 182, 169, 157, 145, 133, 122, 111, 101, 92, 83, 74,
        66, 59, 52, 45, 39, 34, 29, 25, 21, 17, 14, 12, 10, 9, 8, 8,
        255, 248, 240, 233, 225, 218, 210, 203, 196, 189, 182, 176, 169, 163, 156,
        150, 144, 138, 133, 127, 121, 116, 111, 106, 101, 96, 91, 86, 82, 77, 73, 69,
        65, 61, 57, 54, 50, 47, 44, 41, 38, 35, 32, 29, 27, 25, 22, 20, 18, 16, 15,
        13, 12, 10, 9, 8, 7, 6, 6, 5, 5, 4, 4, 4,
    ];
    // csharpier-ignore-end

    internal static bool IsDirectional(PredictionMode mode) => mode is >= PredictionMode.V and <= PredictionMode.D67;

    // The prediction angle of a directional mode and its coded angle delta (-3 to 3).
    internal static int Angle(PredictionMode mode, int angleDelta) => ModeToAngle[(int)mode] + angleDelta * AngleStep;

    // av1_predict_intra_block after its availability step: predicts the transform block at plane[offset], reading
    // its reconstructed neighbours around that offset in the same plane (row stride `stride`).
    internal static void Predict(
        PredictionMode mode,
        int angleDelta,
        FilterIntraMode? filterIntra,
        TxSize txSize,
        in IntraEdges edges,
        Span<ushort> plane,
        int offset,
        int stride,
        int bitDepth
    )
    {
        if (filterIntra is null && !IsDirectional(mode))
            NonDirectional(mode, txSize, edges, plane, offset, stride, bitDepth);
        else
            DirectionalOrFilter(mode, Angle(mode, angleDelta), filterIntra, txSize, edges, plane, offset, stride, bitDepth);
    }

    private static void Fill(Span<ushort> plane, int offset, int stride, int w, int h, int value)
    {
        for (int r = 0; r < h; r++)
            plane.Slice(offset + r * stride, w).Fill((ushort)value);
    }

    // The neighbours, above-left included, as both build functions gather them. Returns false, having filled the
    // block, where the mode's one needed side is missing.
    private static void Gather(
        Span<ushort> above,
        Span<ushort> left,
        bool needAbove,
        bool needLeft,
        bool needAboveLeft,
        int numTop,
        int numLeft,
        in IntraEdges edges,
        ReadOnlySpan<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int bitDepth
    )
    {
        int bsize = 128 << (bitDepth - 8);
        int aboveRef = offset - stride;
        int leftRef = offset - 1;
        if (needLeft)
        {
            int i = 0;
            if (edges.LeftPixels > 0)
            {
                for (; i < edges.LeftPixels; i++)
                    left[EdgeStart + i] = plane[leftRef + i * stride];
                if (edges.BottomLeftPixels > 0)
                {
                    for (; i < h + edges.BottomLeftPixels; i++)
                        left[EdgeStart + i] = plane[leftRef + i * stride];
                }

                if (i < numLeft)
                    left.Slice(EdgeStart + i, numLeft - i).Fill(left[EdgeStart + i - 1]);
            }
            else if (edges.TopPixels > 0)
            {
                left.Slice(EdgeStart, numLeft).Fill(plane[aboveRef]);
            }
        }

        if (needAbove)
        {
            if (edges.TopPixels > 0)
            {
                plane.Slice(aboveRef, edges.TopPixels).CopyTo(above[EdgeStart..]);
                int i = edges.TopPixels;
                if (edges.TopRightPixels > 0)
                {
                    plane.Slice(aboveRef + w, edges.TopRightPixels).CopyTo(above[(EdgeStart + w)..]);
                    i += edges.TopRightPixels;
                }

                if (i < numTop)
                    above.Slice(EdgeStart + i, numTop - i).Fill(above[EdgeStart + i - 1]);
            }
            else if (edges.LeftPixels > 0)
            {
                above.Slice(EdgeStart, numTop).Fill(plane[leftRef]);
            }
        }

        if (needAboveLeft)
        {
            int corner =
                edges.TopPixels > 0 && edges.LeftPixels > 0 ? plane[aboveRef - 1]
                : edges.TopPixels > 0 ? plane[aboveRef]
                : edges.LeftPixels > 0 ? plane[leftRef]
                : bsize;
            above[EdgeStart - 1] = (ushort)corner;
            left[EdgeStart - 1] = (ushort)corner;
        }
    }

    // The block takes one value where the mode's one needed side is missing; true when it did.
    private static bool FilledFlat(
        bool needAbove,
        bool needLeft,
        in IntraEdges edges,
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        int bitDepth
    )
    {
        if ((needAbove || edges.LeftPixels != 0) && (needLeft || edges.TopPixels != 0))
            return false;
        int bsize = 128 << (bitDepth - 8);
        int value = needLeft
            ? edges.TopPixels > 0
                ? plane[offset - stride]
                : bsize + 1
            : edges.LeftPixels > 0
                ? plane[offset - 1]
                : bsize - 1;
        Fill(plane, offset, stride, w, h, value);
        return true;
    }

    private static void NonDirectional(
        PredictionMode mode,
        TxSize txSize,
        in IntraEdges edges,
        Span<ushort> plane,
        int offset,
        int stride,
        int bitDepth
    )
    {
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        bool needLeft = IntraEdge.NeedsLeft(mode);
        bool needAbove = IntraEdge.NeedsAbove(mode);
        if (FilledFlat(needAbove, needLeft, edges, plane, offset, stride, w, h, bitDepth))
            return;
        int bsize = 128 << (bitDepth - 8);
        Span<ushort> above = stackalloc ushort[NeighbourPixels];
        Span<ushort> left = stackalloc ushort[NeighbourPixels];
        if (needLeft)
            left.Fill((ushort)(bsize + 1));
        if (needAbove)
            above.Fill((ushort)(bsize - 1));
        Gather(
            above,
            left,
            needAbove,
            needLeft,
            IntraEdge.NeedsAboveLeft(mode),
            w,
            h,
            edges,
            plane,
            offset,
            stride,
            w,
            h,
            bitDepth
        );
        ReadOnlySpan<ushort> a = above[EdgeStart..];
        ReadOnlySpan<ushort> l = left[EdgeStart..];
        switch (mode)
        {
            case PredictionMode.Dc:
                Fill(plane, offset, stride, w, h, Dc(a, l, w, h, edges.TopPixels > 0, edges.LeftPixels > 0, bitDepth));
                break;
            case PredictionMode.Smooth:
                Smooth(plane, offset, stride, w, h, a, l);
                break;
            case PredictionMode.SmoothV:
                SmoothV(plane, offset, stride, w, h, a, l);
                break;
            case PredictionMode.SmoothH:
                SmoothH(plane, offset, stride, w, h, a, l);
                break;
            default:
                Paeth(plane, offset, stride, w, h, above[EdgeStart - 1], a, l);
                break;
        }
    }

    // dc_pred_high[haveLeft][haveTop]: highbd_dc_predictor, its _rect form (a multiply and shift in place of the
    // division by 3 or 5), dc_top, dc_left and dc_128.
    private static int Dc(
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int w,
        int h,
        bool haveTop,
        bool haveLeft,
        int bitDepth
    )
    {
        int sum = 0;
        if (haveTop)
        {
            for (int i = 0; i < w; i++)
                sum += above[i];
        }

        if (haveLeft)
        {
            for (int i = 0; i < h; i++)
                sum += left[i];
        }

        if (!haveTop && !haveLeft)
            return 128 << (bitDepth - 8);
        if (!haveLeft)
            return (sum + (w >> 1)) / w;
        if (!haveTop)
            return (sum + (h >> 1)) / h;
        if (w == h)
            return (sum + w) / (2 * w);
        int shift1 = System.Numerics.BitOperations.Log2((uint)Math.Min(w, h));
        long multiplier = Math.Max(w, h) == 2 * Math.Min(w, h) ? 0xAAAB : 0x6667;
        return (int)(((sum + ((w + h) >> 1)) >> shift1) * multiplier >> 17);
    }

    private static void Smooth(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        int below = left[h - 1];
        int right = above[w - 1];
        ReadOnlySpan<byte> weightsW = SmoothWeights[(w - 4)..];
        ReadOnlySpan<byte> weightsH = SmoothWeights[(h - 4)..];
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

    private static void SmoothV(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        int below = left[h - 1];
        ReadOnlySpan<byte> weights = SmoothWeights[(h - 4)..];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                plane[offset + r * stride + c] = (ushort)((weights[r] * above[c] + (256 - weights[r]) * below + 128) >> 8);
        }
    }

    private static void SmoothH(
        Span<ushort> plane,
        int offset,
        int stride,
        int w,
        int h,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left
    )
    {
        int right = above[w - 1];
        ReadOnlySpan<byte> weights = SmoothWeights[(w - 4)..];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                plane[offset + r * stride + c] = (ushort)((weights[c] * left[r] + (256 - weights[c]) * right + 128) >> 8);
        }
    }

    private static void Paeth(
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

    private static void DirectionalOrFilter(
        PredictionMode mode,
        int angle,
        FilterIntraMode? filterIntra,
        TxSize txSize,
        in IntraEdges edges,
        Span<ushort> plane,
        int offset,
        int stride,
        int bitDepth
    )
    {
        int w = TxSizes.Width(txSize);
        int h = TxSizes.Height(txSize);
        int bsize = 128 << (bitDepth - 8);
        Span<ushort> above = stackalloc ushort[NeighbourPixels];
        Span<ushort> left = stackalloc ushort[NeighbourPixels];
        left.Fill((ushort)(bsize + 1));
        above.Fill((ushort)(bsize - 1));
        bool needLeft;
        bool needAbove;
        bool needAboveLeft;
        if (filterIntra is not null)
        {
            needLeft = needAbove = needAboveLeft = true;
        }
        else
        {
            needAbove = angle < 180;
            needLeft = angle > 90;
            needAboveLeft = true;
        }

        if (FilledFlat(needAbove, needLeft, edges, plane, offset, stride, w, h, bitDepth))
            return;
        int numLeft = h + (edges.BottomLeftPixels >= 0 ? w : 0);
        int numTop = w + (edges.TopRightPixels >= 0 ? h : 0);
        Gather(above, left, needAbove, needLeft, needAboveLeft, numTop, numLeft, edges, plane, offset, stride, w, h, bitDepth);
        if (filterIntra is FilterIntraMode filterMode)
        {
            FilterIntra.Predict(plane, offset, stride, txSize, above, EdgeStart - 1, left, EdgeStart, filterMode, bitDepth);
            return;
        }

        bool upsampleAbove = false;
        bool upsampleLeft = false;
        if (edges.EdgeFilter)
        {
            bool needRight = angle < 90;
            bool needBottom = angle > 180;
            if (angle != 90 && angle != 180)
            {
                if (needAbove && needLeft && w + h >= 24)
                    IntraEdge.FilterCorner(above, EdgeStart - 1, left, EdgeStart - 1);
                if (needAbove && edges.TopPixels > 0)
                {
                    int strength = IntraEdge.FilterStrength(w, h, angle - 90, edges.EdgeFilterType);
                    int n = edges.TopPixels + 1 + (needRight ? h : 0);
                    IntraEdge.Filter(above[(EdgeStart - 1)..], n, strength);
                }

                if (needLeft && edges.LeftPixels > 0)
                {
                    int strength = IntraEdge.FilterStrength(h, w, angle - 180, edges.EdgeFilterType);
                    int n = edges.LeftPixels + 1 + (needBottom ? w : 0);
                    IntraEdge.Filter(left[(EdgeStart - 1)..], n, strength);
                }
            }

            upsampleAbove = IntraEdge.UseUpsample(w, h, angle - 90, edges.EdgeFilterType);
            if (needAbove && upsampleAbove)
                IntraEdge.Upsample(above, EdgeStart, w + (needRight ? h : 0), bitDepth);
            upsampleLeft = IntraEdge.UseUpsample(h, w, angle - 180, edges.EdgeFilterType);
            if (needLeft && upsampleLeft)
                IntraEdge.Upsample(left, EdgeStart, h + (needBottom ? w : 0), bitDepth);
        }

        Directional(plane, offset, stride, w, h, above, left, upsampleAbove ? 1 : 0, upsampleLeft ? 1 : 0, angle);
    }

    // highbd_dr_predictor. above[EdgeStart] and left[EdgeStart] are the first samples of the (upsampled) edges.
    private static void Directional(
        Span<ushort> plane,
        int offset,
        int stride,
        int bw,
        int bh,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int upsampleAbove,
        int upsampleLeft,
        int angle
    )
    {
        if (angle == 90)
        {
            for (int r = 0; r < bh; r++)
                above.Slice(EdgeStart, bw).CopyTo(plane.Slice(offset + r * stride, bw));
            return;
        }

        if (angle == 180)
        {
            for (int r = 0; r < bh; r++)
                plane.Slice(offset + r * stride, bw).Fill(left[EdgeStart + r]);
            return;
        }

        int dx =
            angle is > 0 and < 90 ? Derivative[angle]
            : angle is > 90 and < 180 ? Derivative[180 - angle]
            : 1;
        int dy =
            angle is > 90 and < 180 ? Derivative[angle - 90]
            : angle is > 180 and < 270 ? Derivative[270 - angle]
            : 1;
        if (angle < 90)
            Zone1(plane, offset, stride, bw, bh, above, upsampleAbove, dx);
        else if (angle < 180)
            Zone2(plane, offset, stride, bw, bh, above, left, upsampleAbove, upsampleLeft, dx, dy);
        else
            Zone3(plane, offset, stride, bw, bh, left, upsampleLeft, dy);
    }

    private static void Zone1(
        Span<ushort> plane,
        int offset,
        int stride,
        int bw,
        int bh,
        ReadOnlySpan<ushort> above,
        int upsample,
        int dx
    )
    {
        int maxBaseX = ((bw + bh) - 1) << upsample;
        int fracBits = 6 - upsample;
        int baseInc = 1 << upsample;
        int x = dx;
        for (int r = 0; r < bh; r++, x += dx)
        {
            int baseX = x >> fracBits;
            int shift = ((x << upsample) & 0x3F) >> 1;
            Span<ushort> row = plane.Slice(offset + r * stride, bw);
            if (baseX >= maxBaseX)
            {
                for (int i = r; i < bh; i++)
                    plane.Slice(offset + i * stride, bw).Fill(above[EdgeStart + maxBaseX]);
                return;
            }

            for (int c = 0; c < bw; c++, baseX += baseInc)
            {
                row[c] =
                    baseX < maxBaseX
                        ? (ushort)((above[EdgeStart + baseX] * (32 - shift) + above[EdgeStart + baseX + 1] * shift + 16) >> 5)
                        : above[EdgeStart + maxBaseX];
            }
        }
    }

    private static void Zone2(
        Span<ushort> plane,
        int offset,
        int stride,
        int bw,
        int bh,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> left,
        int upsampleAbove,
        int upsampleLeft,
        int dx,
        int dy
    )
    {
        int minBaseX = -(1 << upsampleAbove);
        int fracBitsX = 6 - upsampleAbove;
        int fracBitsY = 6 - upsampleLeft;
        for (int r = 0; r < bh; r++)
        {
            for (int c = 0; c < bw; c++)
            {
                int y = r + 1;
                int x = (c << 6) - y * dx;
                int baseX = x >> fracBitsX;
                int value;
                if (baseX >= minBaseX)
                {
                    int shift = ((x * (1 << upsampleAbove)) & 0x3F) >> 1;
                    value = above[EdgeStart + baseX] * (32 - shift) + above[EdgeStart + baseX + 1] * shift;
                }
                else
                {
                    x = c + 1;
                    y = (r << 6) - x * dy;
                    int baseY = y >> fracBitsY;
                    int shift = ((y * (1 << upsampleLeft)) & 0x3F) >> 1;
                    value = left[EdgeStart + baseY] * (32 - shift) + left[EdgeStart + baseY + 1] * shift;
                }

                plane[offset + r * stride + c] = (ushort)((value + 16) >> 5);
            }
        }
    }

    private static void Zone3(
        Span<ushort> plane,
        int offset,
        int stride,
        int bw,
        int bh,
        ReadOnlySpan<ushort> left,
        int upsample,
        int dy
    )
    {
        int maxBaseY = (bw + bh - 1) << upsample;
        int fracBits = 6 - upsample;
        int baseInc = 1 << upsample;
        int y = dy;
        for (int c = 0; c < bw; c++, y += dy)
        {
            int baseY = y >> fracBits;
            int shift = ((y << upsample) & 0x3F) >> 1;
            for (int r = 0; r < bh; r++, baseY += baseInc)
            {
                if (baseY < maxBaseY)
                {
                    plane[offset + r * stride + c] = (ushort)(
                        (left[EdgeStart + baseY] * (32 - shift) + left[EdgeStart + baseY + 1] * shift + 16) >> 5
                    );
                }
                else
                {
                    for (; r < bh; r++)
                        plane[offset + r * stride + c] = left[EdgeStart + maxBaseY];
                    break;
                }
            }
        }
    }
}
