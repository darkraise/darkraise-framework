using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

/// <summary>An 8x8 block of 32-bit lanes, a vector for each row, or for each column once it is transposed.</summary>
[InlineArray(8)]
internal struct LaneBlock256
{
    private Vector256<int> _row;
}

/// <summary>Half of an 8x8 block of 32-bit lanes: its first or last four columns, a vector for each row.</summary>
[InlineArray(8)]
internal struct LaneBlock128
{
    private Vector128<int> _row;
}

internal static class LaneBlocks
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transpose(ref LaneBlock256 x)
    {
        Vector256<int> r0 = Vector256.Create(x[0].GetLower(), x[4].GetLower()),
            r1 = Vector256.Create(x[1].GetLower(), x[5].GetLower()),
            r2 = Vector256.Create(x[2].GetLower(), x[6].GetLower()),
            r3 = Vector256.Create(x[3].GetLower(), x[7].GetLower()),
            r4 = Vector256.Create(x[0].GetUpper(), x[4].GetUpper()),
            r5 = Vector256.Create(x[1].GetUpper(), x[5].GetUpper()),
            r6 = Vector256.Create(x[2].GetUpper(), x[6].GetUpper()),
            r7 = Vector256.Create(x[3].GetUpper(), x[7].GetUpper());
        (x[0], x[1], x[2], x[3]) = Turn(r0, r1, r2, r3);
        (x[4], x[5], x[6], x[7]) = Turn(r4, r5, r6, r7);
    }

    // Each half of 128 bits is a 4x4 block of its own.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<int>, Vector256<int>, Vector256<int>, Vector256<int>) Turn(
        Vector256<int> a,
        Vector256<int> b,
        Vector256<int> c,
        Vector256<int> d
    )
    {
        Vector256<int> ac = SimdOps.ZipLower(a, c),
            ca = SimdOps.ZipUpper(a, c),
            bd = SimdOps.ZipLower(b, d),
            db = SimdOps.ZipUpper(b, d);
        return (SimdOps.ZipLower(ac, bd), SimdOps.ZipUpper(ac, bd), SimdOps.ZipLower(ca, db), SimdOps.ZipUpper(ca, db));
    }

    /// <summary>The two halves of a block, turned into those of its transpose.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transpose(ref LaneBlock128 left, ref LaneBlock128 right)
    {
        (Vector128<int>, Vector128<int>, Vector128<int>, Vector128<int>) below = Turn(left[4], left[5], left[6], left[7]);
        (left[0], left[1], left[2], left[3]) = Turn(left[0], left[1], left[2], left[3]);
        (left[4], left[5], left[6], left[7]) = Turn(right[0], right[1], right[2], right[3]);
        (right[4], right[5], right[6], right[7]) = Turn(right[4], right[5], right[6], right[7]);
        (right[0], right[1], right[2], right[3]) = below;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (Vector128<int>, Vector128<int>, Vector128<int>, Vector128<int>) Turn(
        Vector128<int> a,
        Vector128<int> b,
        Vector128<int> c,
        Vector128<int> d
    )
    {
        Vector128<int> ac = SimdOps.ZipLower(a, c),
            ca = SimdOps.ZipUpper(a, c),
            bd = SimdOps.ZipLower(b, d),
            db = SimdOps.ZipUpper(b, d);
        return (SimdOps.ZipLower(ac, bd), SimdOps.ZipUpper(ac, bd), SimdOps.ZipLower(ca, db), SimdOps.ZipUpper(ca, db));
    }

    /// <summary>An 8x8 block of 16-bit lanes, turned.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transpose(
        ref Vector128<short> v0,
        ref Vector128<short> v1,
        ref Vector128<short> v2,
        ref Vector128<short> v3,
        ref Vector128<short> v4,
        ref Vector128<short> v5,
        ref Vector128<short> v6,
        ref Vector128<short> v7
    )
    {
        Vector128<short> a0 = SimdOps.ZipLower(v0, v4),
            a1 = SimdOps.ZipUpper(v0, v4),
            a2 = SimdOps.ZipLower(v1, v5),
            a3 = SimdOps.ZipUpper(v1, v5),
            a4 = SimdOps.ZipLower(v2, v6),
            a5 = SimdOps.ZipUpper(v2, v6),
            a6 = SimdOps.ZipLower(v3, v7),
            a7 = SimdOps.ZipUpper(v3, v7);
        Vector128<short> b0 = SimdOps.ZipLower(a0, a4),
            b1 = SimdOps.ZipUpper(a0, a4),
            b2 = SimdOps.ZipLower(a1, a5),
            b3 = SimdOps.ZipUpper(a1, a5),
            b4 = SimdOps.ZipLower(a2, a6),
            b5 = SimdOps.ZipUpper(a2, a6),
            b6 = SimdOps.ZipLower(a3, a7),
            b7 = SimdOps.ZipUpper(a3, a7);
        v0 = SimdOps.ZipLower(b0, b4);
        v1 = SimdOps.ZipUpper(b0, b4);
        v2 = SimdOps.ZipLower(b1, b5);
        v3 = SimdOps.ZipUpper(b1, b5);
        v4 = SimdOps.ZipLower(b2, b6);
        v5 = SimdOps.ZipUpper(b2, b6);
        v6 = SimdOps.ZipLower(b3, b7);
        v7 = SimdOps.ZipUpper(b3, b7);
    }
}
