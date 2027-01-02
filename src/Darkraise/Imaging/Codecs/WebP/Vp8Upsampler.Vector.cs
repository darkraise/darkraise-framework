// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/upsampling.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// UpsampleRgbaLinePair_C in 128-bit lanes, equal to UpsampleLinePairScalar: eight pixel pairs at a time, one 16-bit
// lane per pair, with u and v interpolated in their own lanes. The scalar body packs both into one word; no channel
// sum passes 2^12, so no bit crosses from one channel into the other's low byte and the separate lanes give the same
// values. The first pixel, the pairs left over and the last pixel of an even row run the scalar code.
internal static partial class Vp8Upsampler
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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
        for (; x + 7 <= lastPixelPair; x += 8)
        {
            Chroma(topU, curU, x, out Vector128<ushort> topU0, out Vector128<ushort> topU1, out var bottomU0, out var bottomU1);
            Chroma(topV, curV, x, out Vector128<ushort> topV0, out Vector128<ushort> topV1, out var bottomV0, out var bottomV1);
            SixteenPixels(topY, topU0, topU1, topV0, topV1, topDst, 2 * x - 1);
            if (bottom)
                SixteenPixels(bottomY, bottomU0, bottomU1, bottomV0, bottomV1, bottomDst, 2 * x - 1);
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

    // One chroma channel of pairs x to x + 7, the samples of the 16 pixels from 2x - 1 in order: the top row takes diag12 +
    // top-left and diag03 + top by turns, the bottom row diag03 + left and diag12 + current.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Chroma(
        ReadOnlySpan<byte> above,
        ReadOnlySpan<byte> current,
        int x,
        out Vector128<ushort> top0,
        out Vector128<ushort> top1,
        out Vector128<ushort> bottom0,
        out Vector128<ushort> bottom1
    )
    {
        ref byte t0 = ref MemoryMarshal.GetReference(above.Slice(x - 1, 9));
        ref byte c0 = ref MemoryMarshal.GetReference(current.Slice(x - 1, 9));
        Vector128<ushort> tl = LoadEight(ref t0),
            t = LoadEight(ref Unsafe.Add(ref t0, 1)),
            l = LoadEight(ref c0),
            c = LoadEight(ref Unsafe.Add(ref c0, 1));
        Vector128<ushort> tPlusL = t + l,
            tlPlusC = tl + c;
        Vector128<ushort> avg = tPlusL + tlPlusC + Vector128.Create((ushort)8);
        Vector128<ushort> diag12 = (avg + (tPlusL << 1)) >>> 3,
            diag03 = (avg + (tlPlusC << 1)) >>> 3;
        ByTurns((diag12 + tl) >>> 1, (diag03 + t) >>> 1, out top0, out top1);
        ByTurns((diag03 + l) >>> 1, (diag12 + c) >>> 1, out bottom0, out bottom1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> LoadEight(ref byte samples) =>
        Vector128.WidenLower(Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref samples)).AsByte());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ByTurns(
        Vector128<ushort> odd,
        Vector128<ushort> even,
        out Vector128<ushort> first,
        out Vector128<ushort> second
    )
    {
        first = SimdOps.ZipLower(odd.AsInt16(), even.AsInt16()).AsUInt16();
        second = SimdOps.ZipUpper(odd.AsInt16(), even.AsInt16()).AsUInt16();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SixteenPixels(
        ReadOnlySpan<byte> lumaRow,
        Vector128<ushort> u0,
        Vector128<ushort> u1,
        Vector128<ushort> v0,
        Vector128<ushort> v1,
        Span<byte> dst,
        int first
    )
    {
        Vector128<byte> luma = Vector128.Create(lumaRow.Slice(first, 16));
        ref byte to = ref MemoryMarshal.GetReference(dst.Slice(4 * first, 64));
        Rgba8(Vector128.WidenLower(luma), u0, v0, ref to);
        Rgba8(Vector128.WidenUpper(luma), u1, v1, ref Unsafe.Add(ref to, 32));
    }

    // VP8YuvToRgba for eight pixels, alpha 255. Red and green stay within 16 signed bits; blue passes them, so it is held
    // at 0 by an unsigned subtraction that saturates.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Rgba8(Vector128<ushort> y, Vector128<ushort> u, Vector128<ushort> v, ref byte to)
    {
        y <<= 8;
        u <<= 8;
        v <<= 8;
        Vector128<short> luma = SimdOps.MultiplyHigh(y, Vector128.Create((ushort)19077)).AsInt16();
        Vector128<short> r =
            luma - Vector128.Create((short)14234) + SimdOps.MultiplyHigh(v, Vector128.Create((ushort)26149)).AsInt16();
        Vector128<short> g =
            luma
            + Vector128.Create((short)8708)
            - SimdOps.MultiplyHigh(u, Vector128.Create((ushort)6419)).AsInt16()
            - SimdOps.MultiplyHigh(v, Vector128.Create((ushort)13320)).AsInt16();
        Vector128<ushort> b = Vector128.SubtractSaturate(
            luma.AsUInt16() + SimdOps.MultiplyHigh(u, Vector128.Create((ushort)33050)),
            Vector128.Create((ushort)17685)
        );
        Vector128<short> rg = Clip8Lanes(r >> YuvFix2) | (Clip8Lanes(g >> YuvFix2) << 8);
        Vector128<short> ba = Clip8Lanes((b >>> YuvFix2).AsInt16()) | Vector128.Create(unchecked((short)0xFF00));
        SimdOps.ZipLower(rg, ba).AsByte().StoreUnsafe(ref to);
        SimdOps.ZipUpper(rg, ba).AsByte().StoreUnsafe(ref to, 16);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Clip8Lanes(Vector128<short> v) =>
        Vector128.Min(Vector128.Max(v, Vector128<short>.Zero), Vector128.Create((short)255));
}
