// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/upsampling.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.WebP;

// UpsampleRgbaLinePair_C in 128-bit lanes, equal to UpsampleLinePairScalar: four pixel pairs at a time, one 32-bit
// lane per pair, with u and v interpolated in their own lanes. The scalar body packs both into one word; no channel
// sum passes 2^12, so no bit crosses from one channel into the other's low byte and the separate lanes give the same
// values. The first pixel, the pairs left over and the last pixel of an even row run the scalar code.
internal static partial class Vp8Upsampler
{
    internal static void UpsampleLinePairV128(
        ReadOnlySpan<byte> topY,
        ReadOnlySpan<byte> bottomY,
        ReadOnlySpan<byte> topU,
        ReadOnlySpan<byte> topV,
        ReadOnlySpan<byte> curU,
        ReadOnlySpan<byte> curV,
        Span<byte> topDst,
        Span<byte> bottomDst,
        int len
    )
    {
        bool bottom = !bottomY.IsEmpty;
        int lastPixelPair = (len - 1) >> 1;
        uint tlUv = LoadUv(topU[0], topV[0]);
        uint lUv = LoadUv(curU[0], curV[0]);
        Put(topY[0], (3 * tlUv + lUv + 0x00020002u) >> 2, topDst, 0);
        if (bottom)
            Put(bottomY[0], (3 * lUv + tlUv + 0x00020002u) >> 2, bottomDst, 0);
        int x = 1;
        for (; x + 3 <= lastPixelPair; x += 4)
        {
            FourPairs(topY, topU, topV, curU, curV, topDst, x, top: true);
            if (bottom)
                FourPairs(bottomY, topU, topV, curU, curV, bottomDst, x, top: false);
        }
        if (x > 1)
        {
            tlUv = LoadUv(topU[x - 1], topV[x - 1]);
            lUv = LoadUv(curU[x - 1], curV[x - 1]);
        }
        for (; x <= lastPixelPair; ++x)
        {
            uint tUv = LoadUv(topU[x], topV[x]);
            uint uv = LoadUv(curU[x], curV[x]);
            uint avg = tlUv + tUv + lUv + uv + 0x00080008u;
            uint diag12 = (avg + 2 * (tUv + lUv)) >> 3;
            uint diag03 = (avg + 2 * (tlUv + uv)) >> 3;
            Put(topY[2 * x - 1], (diag12 + tlUv) >> 1, topDst, 2 * x - 1);
            Put(topY[2 * x], (diag03 + tUv) >> 1, topDst, 2 * x);
            if (bottom)
            {
                Put(bottomY[2 * x - 1], (diag03 + lUv) >> 1, bottomDst, 2 * x - 1);
                Put(bottomY[2 * x], (diag12 + uv) >> 1, bottomDst, 2 * x);
            }
            tlUv = tUv;
            lUv = uv;
        }
        if ((len & 1) == 0)
        {
            Put(topY[len - 1], (3 * tlUv + lUv + 0x00020002u) >> 2, topDst, len - 1);
            if (bottom)
                Put(bottomY[len - 1], (3 * lUv + tlUv + 0x00020002u) >> 2, bottomDst, len - 1);
        }
    }

    // Pixels 2x - 1 to 2x + 6 of one output row: the top row takes diag12 + top-left beside diag03 + top, the bottom
    // row diag03 + left beside diag12 + current.
    private static void FourPairs(
        ReadOnlySpan<byte> lumaRow,
        ReadOnlySpan<byte> topU,
        ReadOnlySpan<byte> topV,
        ReadOnlySpan<byte> curU,
        ReadOnlySpan<byte> curV,
        Span<byte> dst,
        int x,
        bool top
    )
    {
        (Vector128<int> oddU, Vector128<int> evenU) = Chroma(topU, curU, x, top);
        (Vector128<int> oddV, Vector128<int> evenV) = Chroma(topV, curV, x, top);
        int first = 2 * x - 1;
        Vector128<int> oddY = Vector128.Create(lumaRow[first], lumaRow[first + 2], lumaRow[first + 4], lumaRow[first + 6]);
        Vector128<int> evenY = Vector128.Create(lumaRow[first + 1], lumaRow[first + 3], lumaRow[first + 5], lumaRow[first + 7]);
        Vector128<int> odd = Rgba4(oddY, oddU, oddV);
        Vector128<int> even = Rgba4(evenY, evenU, evenV);

        Vector128<int> lanes13 = Vector128.Create(0, -1, 0, -1);
        Vector128<int> low = Vector128.ConditionalSelect(
            lanes13,
            Vector128.Shuffle(even, Vector128.Create(0, 0, 1, 1)),
            Vector128.Shuffle(odd, Vector128.Create(0, 0, 1, 1))
        );
        Vector128<int> high = Vector128.ConditionalSelect(
            lanes13,
            Vector128.Shuffle(even, Vector128.Create(2, 2, 3, 3)),
            Vector128.Shuffle(odd, Vector128.Create(2, 2, 3, 3))
        );
        low.AsByte().CopyTo(dst.Slice(4 * first, 16));
        high.AsByte().CopyTo(dst.Slice(4 * first + 16, 16));
    }

    // One chroma channel of pairs x to x + 3: the odd and even pixels' samples of the top or the bottom row.
    private static (Vector128<int> Odd, Vector128<int> Even) Chroma(
        ReadOnlySpan<byte> above,
        ReadOnlySpan<byte> current,
        int x,
        bool top
    )
    {
        Vector128<int> tl = Vector128.Create(above[x - 1], above[x], above[x + 1], above[x + 2]);
        Vector128<int> t = Vector128.Create(above[x], above[x + 1], above[x + 2], above[x + 3]);
        Vector128<int> l = Vector128.Create(current[x - 1], current[x], current[x + 1], current[x + 2]);
        Vector128<int> c = Vector128.Create(current[x], current[x + 1], current[x + 2], current[x + 3]);
        Vector128<int> avg = tl + t + l + c + Vector128.Create(8);
        Vector128<int> diag12 = Vector128.ShiftRightArithmetic(avg + Vector128.ShiftLeft(t + l, 1), 3);
        Vector128<int> diag03 = Vector128.ShiftRightArithmetic(avg + Vector128.ShiftLeft(tl + c, 1), 3);
        return top
            ? (Vector128.ShiftRightArithmetic(diag12 + tl, 1), Vector128.ShiftRightArithmetic(diag03 + t, 1))
            : (Vector128.ShiftRightArithmetic(diag03 + l, 1), Vector128.ShiftRightArithmetic(diag12 + c, 1));
    }

    // VP8YuvToRgba for four pixels: each lane one little-endian RGBA word, alpha 255.
    private static Vector128<int> Rgba4(Vector128<int> y, Vector128<int> u, Vector128<int> v)
    {
        Vector128<int> luma = Vector128.ShiftRightArithmetic(y * Vector128.Create(19077), 8);
        Vector128<int> r = Clip8Lanes(
            luma + Vector128.ShiftRightArithmetic(v * Vector128.Create(26149), 8) - Vector128.Create(14234)
        );
        Vector128<int> g = Clip8Lanes(
            luma
                - Vector128.ShiftRightArithmetic(u * Vector128.Create(6419), 8)
                - Vector128.ShiftRightArithmetic(v * Vector128.Create(13320), 8)
                + Vector128.Create(8708)
        );
        Vector128<int> b = Clip8Lanes(
            luma + Vector128.ShiftRightArithmetic(u * Vector128.Create(33050), 8) - Vector128.Create(17685)
        );
        return r | Vector128.ShiftLeft(g, 8) | Vector128.ShiftLeft(b, 16) | Vector128.Create(unchecked((int)0xff000000));
    }

    // VP8Clip8: clamp to 0 - 2^14 - 1, then drop the 6 fraction bits.
    private static Vector128<int> Clip8Lanes(Vector128<int> v) =>
        Vector128.ShiftRightArithmetic(Vector128.Min(Vector128.Max(v, Vector128<int>.Zero), Vector128.Create(YuvMask2)), YuvFix2);
}
