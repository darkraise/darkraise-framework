using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Imaging.Pixels;

// Operations with no cross-platform Vector128/Vector256 equivalent. Each has an Isa entry point (the intrinsic, under
// its IsSupported check, else the fallback) and a Portable one; the dispatching method calls Isa.
internal static class SimdOps
{
    // punpcklwd and punpckhwd: the lower or upper halves of two vectors by turns.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<short> ZipLower(Vector128<short> a, Vector128<short> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackLow(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipLow(a, b);
        return Vector128.Create(a[0], b[0], a[1], b[1], a[2], b[2], a[3], b[3]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<short> ZipUpper(Vector128<short> a, Vector128<short> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipHigh(a, b);
        return Vector128.Create(a[4], b[4], a[5], b[5], a[6], b[6], a[7], b[7]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> ZipLower(Vector128<byte> a, Vector128<byte> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackLow(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipLow(a, b);
        return (Vector128.WidenLower(a) | (Vector128.WidenLower(b) << 8)).AsByte();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> ZipUpper(Vector128<byte> a, Vector128<byte> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipHigh(a, b);
        return (Vector128.WidenUpper(a) | (Vector128.WidenUpper(b) << 8)).AsByte();
    }

    // The same by halves of 128 bits, as the instructions of 256 bits do.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<short> ZipLower(Vector256<short> a, Vector256<short> b) =>
        Avx2.IsSupported
            ? Avx2.UnpackLow(a, b)
            : Vector256.Create(ZipLower(a.GetLower(), b.GetLower()), ZipLower(a.GetUpper(), b.GetUpper()));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<short> ZipUpper(Vector256<short> a, Vector256<short> b) =>
        Avx2.IsSupported
            ? Avx2.UnpackHigh(a, b)
            : Vector256.Create(ZipUpper(a.GetLower(), b.GetLower()), ZipUpper(a.GetUpper(), b.GetUpper()));

    // punpckldq and punpckhdq.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<int> ZipLower(Vector128<int> a, Vector128<int> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackLow(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipLow(a, b);
        return Vector128.Create(a[0], b[0], a[1], b[1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<int> ZipUpper(Vector128<int> a, Vector128<int> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipHigh(a, b);
        return Vector128.Create(a[2], b[2], a[3], b[3]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<int> ZipLower(Vector256<int> a, Vector256<int> b) =>
        Avx2.IsSupported
            ? Avx2.UnpackLow(a, b)
            : Vector256.Create(ZipLower(a.GetLower(), b.GetLower()), ZipLower(a.GetUpper(), b.GetUpper()));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<int> ZipUpper(Vector256<int> a, Vector256<int> b) =>
        Avx2.IsSupported
            ? Avx2.UnpackHigh(a, b)
            : Vector256.Create(ZipUpper(a.GetLower(), b.GetLower()), ZipUpper(a.GetUpper(), b.GetUpper()));

    // punpcklqdq and punpckhqdq. GetLower and GetUpper would pass through memory.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<long> ZipLower(Vector128<long> a, Vector128<long> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackLow(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipLow(a, b);
        return Vector128.Create(a[0], b[0]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<long> ZipUpper(Vector128<long> a, Vector128<long> b)
    {
        if (Sse2.IsSupported)
            return Sse2.UnpackHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.ZipHigh(a, b);
        return Vector128.Create(a[1], b[1]);
    }

    // pmuludq and vpsrlvq: the even lanes of a times those of b, 64 bits wide, each shifted right by a count under 64.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> MultiplyEvenShift(Vector128<uint> a, Vector128<uint> b, Vector128<ulong> count) =>
        MultiplyEvenShiftIsa(a, b, count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> MultiplyEvenShift(Vector256<uint> a, Vector256<uint> b, Vector256<ulong> count) =>
        MultiplyEvenShiftIsa(a, b, count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> MultiplyEvenShiftIsa(Vector128<uint> a, Vector128<uint> b, Vector128<ulong> count)
    {
        if (Avx2.IsSupported)
            return Avx2.ShiftRightLogicalVariable(Sse2.Multiply(a, b), count);
        if (AdvSimd.Arm64.IsSupported)
        {
            Vector64<uint> evenA = AdvSimd.ExtractNarrowingLower(a.AsUInt64());
            Vector64<uint> evenB = AdvSimd.ExtractNarrowingLower(b.AsUInt64());
            return AdvSimd.ShiftLogical(AdvSimd.MultiplyWideningLower(evenA, evenB), -count.AsInt64());
        }
        return MultiplyEvenShiftPortable(a, b, count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> MultiplyEvenShiftIsa(Vector256<uint> a, Vector256<uint> b, Vector256<ulong> count) =>
        Avx2.IsSupported
            ? Avx2.ShiftRightLogicalVariable(Avx2.Multiply(a, b), count)
            : Vector256.Create(
                MultiplyEvenShiftIsa(a.GetLower(), b.GetLower(), count.GetLower()),
                MultiplyEvenShiftIsa(a.GetUpper(), b.GetUpper(), count.GetUpper())
            );

    internal static Vector128<ulong> MultiplyEvenShiftPortable(Vector128<uint> a, Vector128<uint> b, Vector128<ulong> count) =>
        Vector128.Create(((ulong)a[0] * b[0]) >> (int)count[0], ((ulong)a[2] * b[2]) >> (int)count[1]);

    internal static Vector256<ulong> MultiplyEvenShiftPortable(Vector256<uint> a, Vector256<uint> b, Vector256<ulong> count) =>
        Vector256.Create(
            MultiplyEvenShiftPortable(a.GetLower(), b.GetLower(), count.GetLower()),
            MultiplyEvenShiftPortable(a.GetUpper(), b.GetUpper(), count.GetUpper())
        );

    // packssdw: the halves of a and b by turns, each kept within 16 bits.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<short> NarrowHalves(Vector256<int> a, Vector256<int> b) =>
        Avx2.IsSupported
            ? Avx2.PackSignedSaturate(a, b)
            : Vector256.Create(
                Vector128.NarrowWithSaturation(a.GetLower(), b.GetLower()),
                Vector128.NarrowWithSaturation(a.GetUpper(), b.GetUpper())
            );

    // pmaddwd: each 32-bit lane is a[2i] * b[2i] + a[2i + 1] * b[2i + 1], wrapping.
    public static Vector128<int> MultiplyAddAdjacent(Vector128<short> a, Vector128<short> b) => MultiplyAddAdjacentIsa(a, b);

    public static Vector256<int> MultiplyAddAdjacent(Vector256<short> a, Vector256<short> b) => MultiplyAddAdjacentIsa(a, b);

    internal static Vector128<int> MultiplyAddAdjacentIsa(Vector128<short> a, Vector128<short> b)
    {
        if (Sse2.IsSupported)
            return Sse2.MultiplyAddAdjacent(a, b);
        if (AdvSimd.Arm64.IsSupported)
        {
            Vector128<int> lower = AdvSimd.MultiplyWideningLower(a.GetLower(), b.GetLower());
            Vector128<int> upper = AdvSimd.MultiplyWideningUpper(a, b);
            return AdvSimd.Arm64.AddPairwise(lower, upper);
        }
        return MultiplyAddAdjacentPortable(a, b);
    }

    internal static Vector256<int> MultiplyAddAdjacentIsa(Vector256<short> a, Vector256<short> b)
    {
        if (Avx2.IsSupported)
            return Avx2.MultiplyAddAdjacent(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return Vector256.Create(
                MultiplyAddAdjacentIsa(a.GetLower(), b.GetLower()),
                MultiplyAddAdjacentIsa(a.GetUpper(), b.GetUpper())
            );
        return MultiplyAddAdjacentPortable(a, b);
    }

    internal static Vector128<int> MultiplyAddAdjacentPortable(Vector128<short> a, Vector128<short> b)
    {
        Vector128<int> ai = a.AsInt32(),
            bi = b.AsInt32();
        return (((ai << 16) >> 16) * ((bi << 16) >> 16)) + ((ai >> 16) * (bi >> 16));
    }

    internal static Vector256<int> MultiplyAddAdjacentPortable(Vector256<short> a, Vector256<short> b)
    {
        Vector256<int> ai = a.AsInt32(),
            bi = b.AsInt32();
        return (((ai << 16) >> 16) * ((bi << 16) >> 16)) + ((ai >> 16) * (bi >> 16));
    }

    // pmulhuw: the upper 16 bits of each product.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> MultiplyHigh(Vector128<ushort> a, Vector128<ushort> b) => MultiplyHighIsa(a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> MultiplyHighIsa(Vector128<ushort> a, Vector128<ushort> b)
    {
        if (Sse2.IsSupported)
            return Sse2.MultiplyHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.UnzipOdd(
                AdvSimd.MultiplyWideningLower(a.GetLower(), b.GetLower()).AsUInt16(),
                AdvSimd.MultiplyWideningUpper(a, b).AsUInt16()
            );
        return MultiplyHighPortable(a, b);
    }

    // pmulhw: the same of signed values.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<short> MultiplyHigh(Vector128<short> a, Vector128<short> b) => MultiplyHighIsa(a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<short> MultiplyHighIsa(Vector128<short> a, Vector128<short> b)
    {
        if (Sse2.IsSupported)
            return Sse2.MultiplyHigh(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.UnzipOdd(
                AdvSimd.MultiplyWideningLower(a.GetLower(), b.GetLower()).AsInt16(),
                AdvSimd.MultiplyWideningUpper(a, b).AsInt16()
            );
        return MultiplyHighPortable(a, b);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<short> MultiplyHigh(Vector256<short> a, Vector256<short> b) => MultiplyHighIsa(a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<short> MultiplyHighIsa(Vector256<short> a, Vector256<short> b) =>
        Avx2.IsSupported
            ? Avx2.MultiplyHigh(a, b)
            : Vector256.Create(MultiplyHighIsa(a.GetLower(), b.GetLower()), MultiplyHighIsa(a.GetUpper(), b.GetUpper()));

    internal static Vector128<short> MultiplyHighPortable(Vector128<short> a, Vector128<short> b) =>
        Vector128.Narrow(
            (Vector128.WidenLower(a) * Vector128.WidenLower(b)) >> 16,
            (Vector128.WidenUpper(a) * Vector128.WidenUpper(b)) >> 16
        );

    internal static Vector128<ushort> MultiplyHighPortable(Vector128<ushort> a, Vector128<ushort> b) =>
        Vector128.Narrow(
            (Vector128.WidenLower(a) * Vector128.WidenLower(b)) >>> 16,
            (Vector128.WidenUpper(a) * Vector128.WidenUpper(b)) >>> 16
        );

    // pshufb: each byte is x[index & 15], or 0 where the index has its top bit set; the 256-bit form shuffles within
    // each 128-bit lane, as Avx2.Shuffle does.
    public static Vector128<byte> Shuffle(Vector128<byte> x, Vector128<byte> indices) => ShuffleIsa(x, indices);

    public static Vector256<byte> Shuffle(Vector256<byte> x, Vector256<byte> indices) => ShuffleIsa(x, indices);

    internal static Vector128<byte> ShuffleIsa(Vector128<byte> x, Vector128<byte> indices)
    {
        if (Ssse3.IsSupported)
            return Ssse3.Shuffle(x, indices);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.VectorTableLookup(x, indices & Vector128.Create((byte)0x8F));
        return ShufflePortable(x, indices);
    }

    internal static Vector256<byte> ShuffleIsa(Vector256<byte> x, Vector256<byte> indices)
    {
        if (Avx2.IsSupported)
            return Avx2.Shuffle(x, indices);
        if (AdvSimd.Arm64.IsSupported)
            return Vector256.Create(ShuffleIsa(x.GetLower(), indices.GetLower()), ShuffleIsa(x.GetUpper(), indices.GetUpper()));
        return ShufflePortable(x, indices);
    }

    // Vector128.Shuffle yields 0 for an index of 16 or more, which a set top bit always gives after the mask.
    internal static Vector128<byte> ShufflePortable(Vector128<byte> x, Vector128<byte> indices) =>
        Vector128.Shuffle(x, indices & Vector128.Create((byte)0x8F));

    internal static Vector256<byte> ShufflePortable(Vector256<byte> x, Vector256<byte> indices) =>
        Vector256.Create(ShufflePortable(x.GetLower(), indices.GetLower()), ShufflePortable(x.GetUpper(), indices.GetUpper()));
}
