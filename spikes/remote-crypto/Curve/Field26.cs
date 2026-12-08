using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RemoteCryptoSpike.Curve;

/// <summary>
/// An element of GF(2^255 - 19) in ten limbs of alternately 26 and 25 bits, with 64-bit products. <c>Mul</c>,
/// <c>Square</c> and <c>Mul121665</c> return carried limbs; <c>Add</c> and <c>Sub</c> do not carry. <c>Sub</c> needs
/// a carried subtrahend, and the multiplying members take a sum or a difference of carried elements.
/// </summary>
internal struct Field26
{
    private const uint Mask26 = (1U << 26) - 1;
    private const uint Mask25 = (1U << 25) - 1;
    private const ulong Mask51 = (1UL << 51) - 1;

    // Twice the prime, limb by limb, so a subtraction never goes below zero.
    private const uint TwoP0 = 2 * ((1U << 26) - 19);
    private const uint TwoPEven = 2 * ((1U << 26) - 1);
    private const uint TwoPOdd = 2 * ((1U << 25) - 1);

    public uint L0,
        L1,
        L2,
        L3,
        L4,
        L5,
        L6,
        L7,
        L8,
        L9;

    public static Field26 Zero => default;

    public static Field26 One => new() { L0 = 1 };

    public static Field26 Add(in Field26 a, in Field26 b)
    {
        Field26 r;
        r.L0 = a.L0 + b.L0;
        r.L1 = a.L1 + b.L1;
        r.L2 = a.L2 + b.L2;
        r.L3 = a.L3 + b.L3;
        r.L4 = a.L4 + b.L4;
        r.L5 = a.L5 + b.L5;
        r.L6 = a.L6 + b.L6;
        r.L7 = a.L7 + b.L7;
        r.L8 = a.L8 + b.L8;
        r.L9 = a.L9 + b.L9;
        return r;
    }

    public static Field26 Sub(in Field26 a, in Field26 b)
    {
        Field26 r;
        r.L0 = a.L0 + TwoP0 - b.L0;
        r.L1 = a.L1 + TwoPOdd - b.L1;
        r.L2 = a.L2 + TwoPEven - b.L2;
        r.L3 = a.L3 + TwoPOdd - b.L3;
        r.L4 = a.L4 + TwoPEven - b.L4;
        r.L5 = a.L5 + TwoPOdd - b.L5;
        r.L6 = a.L6 + TwoPEven - b.L6;
        r.L7 = a.L7 + TwoPOdd - b.L7;
        r.L8 = a.L8 + TwoPEven - b.L8;
        r.L9 = a.L9 + TwoPOdd - b.L9;
        return r;
    }

    // A product a_i * b_j belongs to column (i + j) mod 10, doubled when i and j are both odd and times 19 when
    // i + j is 10 or more. The column sums are generated; they stay below 2^63 for the inputs the type allows.
    public static Field26 Mul(in Field26 a, in Field26 b)
    {
        ulong a0 = a.L0,
            a1 = a.L1,
            a2 = a.L2,
            a3 = a.L3,
            a4 = a.L4;
        ulong a5 = a.L5,
            a6 = a.L6,
            a7 = a.L7,
            a8 = a.L8,
            a9 = a.L9;
        ulong b0 = b.L0,
            b1 = b.L1,
            b2 = b.L2,
            b3 = b.L3,
            b4 = b.L4;
        ulong b5 = b.L5,
            b6 = b.L6,
            b7 = b.L7,
            b8 = b.L8,
            b9 = b.L9;
        ulong b1x2 = b1 * 2;
        ulong b1x38 = b1 * 38;
        ulong b2x19 = b2 * 19;
        ulong b3x2 = b3 * 2;
        ulong b3x19 = b3 * 19;
        ulong b3x38 = b3 * 38;
        ulong b4x19 = b4 * 19;
        ulong b5x2 = b5 * 2;
        ulong b5x19 = b5 * 19;
        ulong b5x38 = b5 * 38;
        ulong b6x19 = b6 * 19;
        ulong b7x2 = b7 * 2;
        ulong b7x19 = b7 * 19;
        ulong b7x38 = b7 * 38;
        ulong b8x19 = b8 * 19;
        ulong b9x19 = b9 * 19;
        ulong b9x38 = b9 * 38;

        ulong m0 = a0 * b0 + a1 * b9x38 + a2 * b8x19 + a3 * b7x38 + a4 * b6x19 + a5 * b5x38 + a6 * b4x19 + a7 * b3x38 + a8 * b2x19 + a9 * b1x38;
        ulong m1 = a0 * b1 + a1 * b0 + a2 * b9x19 + a3 * b8x19 + a4 * b7x19 + a5 * b6x19 + a6 * b5x19 + a7 * b4x19 + a8 * b3x19 + a9 * b2x19;
        ulong m2 = a0 * b2 + a1 * b1x2 + a2 * b0 + a3 * b9x38 + a4 * b8x19 + a5 * b7x38 + a6 * b6x19 + a7 * b5x38 + a8 * b4x19 + a9 * b3x38;
        ulong m3 = a0 * b3 + a1 * b2 + a2 * b1 + a3 * b0 + a4 * b9x19 + a5 * b8x19 + a6 * b7x19 + a7 * b6x19 + a8 * b5x19 + a9 * b4x19;
        ulong m4 = a0 * b4 + a1 * b3x2 + a2 * b2 + a3 * b1x2 + a4 * b0 + a5 * b9x38 + a6 * b8x19 + a7 * b7x38 + a8 * b6x19 + a9 * b5x38;
        ulong m5 = a0 * b5 + a1 * b4 + a2 * b3 + a3 * b2 + a4 * b1 + a5 * b0 + a6 * b9x19 + a7 * b8x19 + a8 * b7x19 + a9 * b6x19;
        ulong m6 = a0 * b6 + a1 * b5x2 + a2 * b4 + a3 * b3x2 + a4 * b2 + a5 * b1x2 + a6 * b0 + a7 * b9x38 + a8 * b8x19 + a9 * b7x38;
        ulong m7 = a0 * b7 + a1 * b6 + a2 * b5 + a3 * b4 + a4 * b3 + a5 * b2 + a6 * b1 + a7 * b0 + a8 * b9x19 + a9 * b8x19;
        ulong m8 = a0 * b8 + a1 * b7x2 + a2 * b6 + a3 * b5x2 + a4 * b4 + a5 * b3x2 + a6 * b2 + a7 * b1x2 + a8 * b0 + a9 * b9x38;
        ulong m9 = a0 * b9 + a1 * b8 + a2 * b7 + a3 * b6 + a4 * b5 + a5 * b4 + a6 * b3 + a7 * b2 + a8 * b1 + a9 * b0;

        return Carry(m0, m1, m2, m3, m4, m5, m6, m7, m8, m9);
    }

    public static Field26 Square(in Field26 a)
    {
        ulong a0 = a.L0,
            a1 = a.L1,
            a2 = a.L2,
            a3 = a.L3,
            a4 = a.L4;
        ulong a5 = a.L5,
            a6 = a.L6,
            a7 = a.L7,
            a8 = a.L8,
            a9 = a.L9;
        ulong a1x2 = a1 * 2;
        ulong a2x2 = a2 * 2;
        ulong a3x2 = a3 * 2;
        ulong a3x4 = a3 * 4;
        ulong a4x2 = a4 * 2;
        ulong a5x2 = a5 * 2;
        ulong a5x4 = a5 * 4;
        ulong a5x38 = a5 * 38;
        ulong a6x2 = a6 * 2;
        ulong a6x19 = a6 * 19;
        ulong a6x38 = a6 * 38;
        ulong a7x2 = a7 * 2;
        ulong a7x4 = a7 * 4;
        ulong a7x38 = a7 * 38;
        ulong a7x76 = a7 * 76;
        ulong a8x2 = a8 * 2;
        ulong a8x19 = a8 * 19;
        ulong a8x38 = a8 * 38;
        ulong a9x2 = a9 * 2;
        ulong a9x38 = a9 * 38;
        ulong a9x76 = a9 * 76;

        ulong m0 = a0 * a0 + a1 * a9x76 + a2 * a8x38 + a3 * a7x76 + a4 * a6x38 + a5 * a5x38;
        ulong m1 = a0 * a1x2 + a2 * a9x38 + a3 * a8x38 + a4 * a7x38 + a5 * a6x38;
        ulong m2 = a0 * a2x2 + a1 * a1x2 + a3 * a9x76 + a4 * a8x38 + a5 * a7x76 + a6 * a6x19;
        ulong m3 = a0 * a3x2 + a1 * a2x2 + a4 * a9x38 + a5 * a8x38 + a6 * a7x38;
        ulong m4 = a0 * a4x2 + a1 * a3x4 + a2 * a2 + a5 * a9x76 + a6 * a8x38 + a7 * a7x38;
        ulong m5 = a0 * a5x2 + a1 * a4x2 + a2 * a3x2 + a6 * a9x38 + a7 * a8x38;
        ulong m6 = a0 * a6x2 + a1 * a5x4 + a2 * a4x2 + a3 * a3x2 + a7 * a9x76 + a8 * a8x19;
        ulong m7 = a0 * a7x2 + a1 * a6x2 + a2 * a5x2 + a3 * a4x2 + a8 * a9x38;
        ulong m8 = a0 * a8x2 + a1 * a7x4 + a2 * a6x2 + a3 * a5x4 + a4 * a4 + a9 * a9x38;
        ulong m9 = a0 * a9x2 + a1 * a8x2 + a2 * a7x2 + a3 * a6x2 + a4 * a5x2;

        return Carry(m0, m1, m2, m3, m4, m5, m6, m7, m8, m9);
    }

    public static Field26 Mul121665(in Field26 a)
    {
        return Carry(
            (ulong)a.L0 * 121665,
            (ulong)a.L1 * 121665,
            (ulong)a.L2 * 121665,
            (ulong)a.L3 * 121665,
            (ulong)a.L4 * 121665,
            (ulong)a.L5 * 121665,
            (ulong)a.L6 * 121665,
            (ulong)a.L7 * 121665,
            (ulong)a.L8 * 121665,
            (ulong)a.L9 * 121665
        );
    }

    /// <summary>The inverse, as a^(p - 2) by the fixed addition chain; zero maps to zero.</summary>
    public static Field26 Invert(in Field26 a)
    {
        Field26 a2 = Square(a);
        Field26 a9 = Mul(SquareTimes(a2, 2), a);
        Field26 a11 = Mul(a9, a2);
        Field26 e5 = Mul(Square(a11), a9);
        Field26 e10 = Mul(SquareTimes(e5, 5), e5);
        Field26 e20 = Mul(SquareTimes(e10, 10), e10);
        Field26 e40 = Mul(SquareTimes(e20, 20), e20);
        Field26 e50 = Mul(SquareTimes(e40, 10), e10);
        Field26 e100 = Mul(SquareTimes(e50, 50), e50);
        Field26 e200 = Mul(SquareTimes(e100, 100), e100);
        Field26 e250 = Mul(SquareTimes(e200, 50), e50);
        return Mul(SquareTimes(e250, 5), a11);
    }

    /// <summary>Swaps a and b when bit is 1 and leaves them when it is 0, without a branch.</summary>
    public static void CSwap(ref Field26 a, ref Field26 b, ulong bit)
    {
        uint mask = (uint)(0UL - bit);
        uint x0 = mask & (a.L0 ^ b.L0);
        uint x1 = mask & (a.L1 ^ b.L1);
        uint x2 = mask & (a.L2 ^ b.L2);
        uint x3 = mask & (a.L3 ^ b.L3);
        uint x4 = mask & (a.L4 ^ b.L4);
        uint x5 = mask & (a.L5 ^ b.L5);
        uint x6 = mask & (a.L6 ^ b.L6);
        uint x7 = mask & (a.L7 ^ b.L7);
        uint x8 = mask & (a.L8 ^ b.L8);
        uint x9 = mask & (a.L9 ^ b.L9);
        a.L0 ^= x0;
        b.L0 ^= x0;
        a.L1 ^= x1;
        b.L1 ^= x1;
        a.L2 ^= x2;
        b.L2 ^= x2;
        a.L3 ^= x3;
        b.L3 ^= x3;
        a.L4 ^= x4;
        b.L4 ^= x4;
        a.L5 ^= x5;
        b.L5 ^= x5;
        a.L6 ^= x6;
        b.L6 ^= x6;
        a.L7 ^= x7;
        b.L7 ^= x7;
        a.L8 ^= x8;
        b.L8 ^= x8;
        a.L9 ^= x9;
        b.L9 ^= x9;
    }

    /// <summary>Reads 32 little-endian bytes, ignoring bit 255.</summary>
    public static Field26 FromBytes(ReadOnlySpan<byte> bytes)
    {
        // A 51-bit slice of the value is one 26-bit limb below one 25-bit limb.
        ulong s0 = BinaryPrimitives.ReadUInt64LittleEndian(bytes) & Mask51;
        ulong s1 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[6..]) >> 3) & Mask51;
        ulong s2 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[12..]) >> 6) & Mask51;
        ulong s3 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[19..]) >> 1) & Mask51;
        ulong s4 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]) >> 12) & Mask51;

        Field26 r;
        r.L0 = (uint)s0 & Mask26;
        r.L1 = (uint)(s0 >> 26);
        r.L2 = (uint)s1 & Mask26;
        r.L3 = (uint)(s1 >> 26);
        r.L4 = (uint)s2 & Mask26;
        r.L5 = (uint)(s2 >> 26);
        r.L6 = (uint)s3 & Mask26;
        r.L7 = (uint)(s3 >> 26);
        r.L8 = (uint)s4 & Mask26;
        r.L9 = (uint)(s4 >> 26);
        return r;
    }

    /// <summary>Writes the canonical 32 little-endian bytes; the final reduction has no branch.</summary>
    public static void ToBytes(in Field26 a, Span<byte> bytes)
    {
        uint t0 = a.L0,
            t1 = a.L1,
            t2 = a.L2,
            t3 = a.L3,
            t4 = a.L4;
        uint t5 = a.L5,
            t6 = a.L6,
            t7 = a.L7,
            t8 = a.L8,
            t9 = a.L9;

        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4, ref t5, ref t6, ref t7, ref t8, ref t9);
        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4, ref t5, ref t6, ref t7, ref t8, ref t9);

        // The value is now below 2^255. Adding 19 and folding maps [p, 2^255) to [0, 19) and leaves the rest
        // offset by 19; adding 2^255 - 19 and dropping bit 255 removes the offset.
        t0 += 19;
        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4, ref t5, ref t6, ref t7, ref t8, ref t9);

        t0 += Mask26 - 18;
        t1 += Mask25;
        t2 += Mask26;
        t3 += Mask25;
        t4 += Mask26;
        t5 += Mask25;
        t6 += Mask26;
        t7 += Mask25;
        t8 += Mask26;
        t9 += Mask25;

        t1 += t0 >> 26;
        t0 &= Mask26;
        t2 += t1 >> 25;
        t1 &= Mask25;
        t3 += t2 >> 26;
        t2 &= Mask26;
        t4 += t3 >> 25;
        t3 &= Mask25;
        t5 += t4 >> 26;
        t4 &= Mask26;
        t6 += t5 >> 25;
        t5 &= Mask25;
        t7 += t6 >> 26;
        t6 &= Mask26;
        t8 += t7 >> 25;
        t7 &= Mask25;
        t9 += t8 >> 26;
        t8 &= Mask26;
        t9 &= Mask25;

        ulong s0 = t0 | ((ulong)t1 << 26);
        ulong s1 = t2 | ((ulong)t3 << 26);
        ulong s2 = t4 | ((ulong)t5 << 26);
        ulong s3 = t6 | ((ulong)t7 << 26);
        ulong s4 = t8 | ((ulong)t9 << 26);

        BinaryPrimitives.WriteUInt64LittleEndian(bytes, s0 | (s1 << 51));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], (s1 >> 13) | (s2 << 38));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], (s2 >> 26) | (s3 << 25));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[24..], (s3 >> 39) | (s4 << 12));
    }

    private static Field26 SquareTimes(Field26 a, int count)
    {
        for (int i = 0; i < count; i++)
        {
            a = Square(a);
        }

        return a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CarryFold(
        ref uint t0,
        ref uint t1,
        ref uint t2,
        ref uint t3,
        ref uint t4,
        ref uint t5,
        ref uint t6,
        ref uint t7,
        ref uint t8,
        ref uint t9
    )
    {
        t1 += t0 >> 26;
        t0 &= Mask26;
        t2 += t1 >> 25;
        t1 &= Mask25;
        t3 += t2 >> 26;
        t2 &= Mask26;
        t4 += t3 >> 25;
        t3 &= Mask25;
        t5 += t4 >> 26;
        t4 &= Mask26;
        t6 += t5 >> 25;
        t5 &= Mask25;
        t7 += t6 >> 26;
        t6 &= Mask26;
        t8 += t7 >> 25;
        t7 &= Mask25;
        t9 += t8 >> 26;
        t8 &= Mask26;
        t0 += 19 * (t9 >> 25);
        t9 &= Mask25;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Field26 Carry(
        ulong m0,
        ulong m1,
        ulong m2,
        ulong m3,
        ulong m4,
        ulong m5,
        ulong m6,
        ulong m7,
        ulong m8,
        ulong m9
    )
    {
        Field26 r;
        m1 += m0 >> 26;
        r.L0 = (uint)m0 & Mask26;
        m2 += m1 >> 25;
        r.L1 = (uint)m1 & Mask25;
        m3 += m2 >> 26;
        r.L2 = (uint)m2 & Mask26;
        m4 += m3 >> 25;
        r.L3 = (uint)m3 & Mask25;
        m5 += m4 >> 26;
        r.L4 = (uint)m4 & Mask26;
        m6 += m5 >> 25;
        r.L5 = (uint)m5 & Mask25;
        m7 += m6 >> 26;
        r.L6 = (uint)m6 & Mask26;
        m8 += m7 >> 25;
        r.L7 = (uint)m7 & Mask25;
        m9 += m8 >> 26;
        r.L8 = (uint)m8 & Mask26;
        r.L9 = (uint)m9 & Mask25;

        ulong low = r.L0 + 19 * (m9 >> 25);
        r.L0 = (uint)low & Mask26;
        r.L1 += (uint)(low >> 26);
        return r;
    }
}
