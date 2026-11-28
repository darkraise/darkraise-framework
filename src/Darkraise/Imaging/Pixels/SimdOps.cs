using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Imaging.Pixels;

// Operations with no cross-platform Vector128/Vector256 equivalent. Each has an Isa entry point (the intrinsic, under
// its IsSupported check, else the fallback) and a Portable one; the dispatching method calls Isa.
internal static class SimdOps
{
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
