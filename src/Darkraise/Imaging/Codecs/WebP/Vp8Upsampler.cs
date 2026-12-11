// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/upsampling.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// libwebp's fancy upsampler (UPSAMPLE_FUNC with VP8YuvToRgba) and the fixed-point conversion of dsp/yuv.h, as
// EmitFancyRGB drives them: row 0 alone with its chroma row mirrored, then row pairs (2k - 1, 2k) between chroma rows
// k - 1 and k, then the last row of an even-height picture alone. Chroma samples are interpolated 9-3-3-1 with two
// channels packed in one 32-bit word, as libwebp does.
internal static partial class Vp8Upsampler
{
    // UpsampleLinePair runs its 128-bit twin wherever 128-bit vectors are accelerated (Vp8Upsampler.Vector.cs).
    private static readonly bool Vectors = SimdSupport.Detected != SimdWidth.Scalar;

    private const int YuvFix2 = 6;
    private const int YuvMask2 = (256 << YuvFix2) - 1;

    private static int MultHi(int v, int coeff) => (v * coeff) >> 8;

    private static byte Clip8(int v) =>
        (v & ~YuvMask2) == 0 ? (byte)(v >> YuvFix2)
        : v < 0 ? (byte)0
        : (byte)255;

    // VP8YuvToRgba: alpha 255.
    private static void YuvToRgba(int y, int u, int v, Span<byte> rgba)
    {
        rgba[0] = Clip8(MultHi(y, 19077) + MultHi(v, 26149) - 14234);
        rgba[1] = Clip8(MultHi(y, 19077) - MultHi(u, 6419) - MultHi(v, 13320) + 8708);
        rgba[2] = Clip8(MultHi(y, 19077) + MultHi(u, 33050) - 17685);
        rgba[3] = 0xff;
    }

    private static uint LoadUv(byte u, byte v) => u | ((uint)v << 16);

    private static void Put(byte y, uint uv, Span<byte> dst, int x) =>
        YuvToRgba(y, (int)(uv & 0xff), (int)(uv >> 16), dst.Slice(4 * x, 4));

    // UpsampleRgbaLinePair_C; bottomY empty means the top row alone.
    internal static void UpsampleLinePair(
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
        if (Vectors)
            UpsampleLinePairV128(topY, bottomY, topU, topV, curU, curV, topDst, bottomDst, len);
        else
            UpsampleLinePairScalar(topY, bottomY, topU, topV, curU, curV, topDst, bottomDst, len);
    }

    internal static void UpsampleLinePairScalar(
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
        for (int x = 1; x <= lastPixelPair; ++x)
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

    // Converts the first `rows` rows of a width x height picture into Rgba8 rows. rows is the picture's height for a
    // complete picture; for a cut one it is the rows EmitFancyRGB has finished, one less than the luma rows emitted
    // (the upsampler holds the last one back until the next row pair).
    internal static void ToRgba(
        ReadOnlySpan<byte> y,
        int yStride,
        ReadOnlySpan<byte> u,
        ReadOnlySpan<byte> v,
        int uvStride,
        int width,
        int height,
        int rows,
        Span<byte> rgba,
        int stride
    )
    {
        if (rows <= 0)
            return;
        int uvWidth = (width + 1) / 2;
        ReadOnlySpan<byte> Row(ReadOnlySpan<byte> plane, int planeStride, int index, int length) =>
            plane.Slice(index * planeStride, length);

        ReadOnlySpan<byte> u0 = Row(u, uvStride, 0, uvWidth);
        ReadOnlySpan<byte> v0 = Row(v, uvStride, 0, uvWidth);
        UpsampleLinePair(Row(y, yStride, 0, width), default, u0, v0, u0, v0, rgba.Slice(0, 4 * width), default, width);
        for (int k = 1; 2 * k < rows; k++)
        {
            UpsampleLinePair(
                Row(y, yStride, 2 * k - 1, width),
                Row(y, yStride, 2 * k, width),
                Row(u, uvStride, k - 1, uvWidth),
                Row(v, uvStride, k - 1, uvWidth),
                Row(u, uvStride, k, uvWidth),
                Row(v, uvStride, k, uvWidth),
                rgba.Slice((2 * k - 1) * stride, 4 * width),
                rgba.Slice(2 * k * stride, 4 * width),
                width
            );
        }
        if (rows == height && (height & 1) == 0 && height > 1)
        {
            ReadOnlySpan<byte> uLast = Row(u, uvStride, height / 2 - 1, uvWidth);
            ReadOnlySpan<byte> vLast = Row(v, uvStride, height / 2 - 1, uvWidth);
            UpsampleLinePair(
                Row(y, yStride, height - 1, width),
                default,
                uLast,
                vLast,
                uLast,
                vLast,
                rgba.Slice((height - 1) * stride, 4 * width),
                default,
                width
            );
        }
    }
}
