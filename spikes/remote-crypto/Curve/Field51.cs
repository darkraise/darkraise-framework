using System.Buffers.Binary;
using System.Runtime.CompilerServices;
#if WIDE_BMI2
using System.Runtime.Intrinsics.X86;
#endif

namespace RemoteCryptoSpike.Curve;

/// <summary>
/// An element of GF(2^255 - 19) in five 51-bit limbs. <c>Mul</c>, <c>Square</c> and <c>Mul121665</c> return limbs
/// below 2^51 + 2^20; <c>Add</c> and <c>Sub</c> do not carry. <c>Sub</c> needs a subtrahend with limbs below 2^53 - 76,
/// and the multiplying members take limbs up to 2^54.
/// </summary>
internal struct Field51
{
    private const ulong Mask = (1UL << 51) - 1;

    // Four times the prime, limb by limb, so a subtraction never goes below zero.
    private const ulong FourP0 = 4 * ((1UL << 51) - 19);
    private const ulong FourP = 4 * ((1UL << 51) - 1);

    public ulong L0,
        L1,
        L2,
        L3,
        L4;

    public static Field51 Zero => default;

    public static Field51 One => new() { L0 = 1 };

    public static Field51 FromUInt32(uint value) => new() { L0 = value };

    public static Field51 Add(in Field51 a, in Field51 b)
    {
        Field51 r;
        r.L0 = a.L0 + b.L0;
        r.L1 = a.L1 + b.L1;
        r.L2 = a.L2 + b.L2;
        r.L3 = a.L3 + b.L3;
        r.L4 = a.L4 + b.L4;
        return r;
    }

    public static Field51 Sub(in Field51 a, in Field51 b)
    {
        Field51 r;
        r.L0 = a.L0 + FourP0 - b.L0;
        r.L1 = a.L1 + FourP - b.L1;
        r.L2 = a.L2 + FourP - b.L2;
        r.L3 = a.L3 + FourP - b.L3;
        r.L4 = a.L4 + FourP - b.L4;
        return r;
    }

    public static Field51 Neg(in Field51 a) => Sub(Zero, a);

    public static Field51 Mul(in Field51 a, in Field51 b)
    {
        ulong a0 = a.L0,
            a1 = a.L1,
            a2 = a.L2,
            a3 = a.L3,
            a4 = a.L4;
        ulong b0 = b.L0,
            b1 = b.L1,
            b2 = b.L2,
            b3 = b.L3,
            b4 = b.L4;
        ulong b1x19 = b1 * 19,
            b2x19 = b2 * 19,
            b3x19 = b3 * 19,
            b4x19 = b4 * 19;

        ulong h0 = 0,
            l0 = 0,
            h1 = 0,
            l1 = 0,
            h2 = 0,
            l2 = 0,
            h3 = 0,
            l3 = 0,
            h4 = 0,
            l4 = 0;

        MulAdd(ref h0, ref l0, a0, b0);
        MulAdd(ref h0, ref l0, a1, b4x19);
        MulAdd(ref h0, ref l0, a2, b3x19);
        MulAdd(ref h0, ref l0, a3, b2x19);
        MulAdd(ref h0, ref l0, a4, b1x19);

        MulAdd(ref h1, ref l1, a0, b1);
        MulAdd(ref h1, ref l1, a1, b0);
        MulAdd(ref h1, ref l1, a2, b4x19);
        MulAdd(ref h1, ref l1, a3, b3x19);
        MulAdd(ref h1, ref l1, a4, b2x19);

        MulAdd(ref h2, ref l2, a0, b2);
        MulAdd(ref h2, ref l2, a1, b1);
        MulAdd(ref h2, ref l2, a2, b0);
        MulAdd(ref h2, ref l2, a3, b4x19);
        MulAdd(ref h2, ref l2, a4, b3x19);

        MulAdd(ref h3, ref l3, a0, b3);
        MulAdd(ref h3, ref l3, a1, b2);
        MulAdd(ref h3, ref l3, a2, b1);
        MulAdd(ref h3, ref l3, a3, b0);
        MulAdd(ref h3, ref l3, a4, b4x19);

        MulAdd(ref h4, ref l4, a0, b4);
        MulAdd(ref h4, ref l4, a1, b3);
        MulAdd(ref h4, ref l4, a2, b2);
        MulAdd(ref h4, ref l4, a3, b1);
        MulAdd(ref h4, ref l4, a4, b0);

        return Carry(h0, l0, h1, l1, h2, l2, h3, l3, h4, l4);
    }

    public static Field51 Square(in Field51 a)
    {
        ulong a0 = a.L0,
            a1 = a.L1,
            a2 = a.L2,
            a3 = a.L3,
            a4 = a.L4;
        ulong d0 = a0 * 2,
            d1 = a1 * 2,
            d2x19 = a2 * 38,
            a3x19 = a3 * 19,
            a4x19 = a4 * 19,
            d4x19 = a4 * 38;

        ulong h0 = 0,
            l0 = 0,
            h1 = 0,
            l1 = 0,
            h2 = 0,
            l2 = 0,
            h3 = 0,
            l3 = 0,
            h4 = 0,
            l4 = 0;

        MulAdd(ref h0, ref l0, a0, a0);
        MulAdd(ref h0, ref l0, d4x19, a1);
        MulAdd(ref h0, ref l0, d2x19, a3);

        MulAdd(ref h1, ref l1, d0, a1);
        MulAdd(ref h1, ref l1, d4x19, a2);
        MulAdd(ref h1, ref l1, a3, a3x19);

        MulAdd(ref h2, ref l2, d0, a2);
        MulAdd(ref h2, ref l2, a1, a1);
        MulAdd(ref h2, ref l2, d4x19, a3);

        MulAdd(ref h3, ref l3, d0, a3);
        MulAdd(ref h3, ref l3, d1, a2);
        MulAdd(ref h3, ref l3, a4, a4x19);

        MulAdd(ref h4, ref l4, d0, a4);
        MulAdd(ref h4, ref l4, d1, a3);
        MulAdd(ref h4, ref l4, a2, a2);

        return Carry(h0, l0, h1, l1, h2, l2, h3, l3, h4, l4);
    }

    public static Field51 Mul121665(in Field51 a)
    {
        Wide(a.L0, 121665, out ulong h0, out ulong l0);
        Wide(a.L1, 121665, out ulong h1, out ulong l1);
        Wide(a.L2, 121665, out ulong h2, out ulong l2);
        Wide(a.L3, 121665, out ulong h3, out ulong l3);
        Wide(a.L4, 121665, out ulong h4, out ulong l4);
        return Carry(h0, l0, h1, l1, h2, l2, h3, l3, h4, l4);
    }

    /// <summary>The inverse, as a^(p - 2) by the fixed addition chain; zero maps to zero.</summary>
    public static Field51 Invert(in Field51 a)
    {
        Field51 t = Pow250(a, out Field51 a11);
        t = SquareTimes(t, 5);
        return Mul(t, a11);
    }

    /// <summary>a^((p - 5) / 8), the exponent of the square root in point decompression.</summary>
    public static Field51 PowP58(in Field51 a)
    {
        Field51 t = Pow250(a, out _);
        t = SquareTimes(t, 2);
        return Mul(t, a);
    }

    /// <summary>Swaps a and b when bit is 1 and leaves them when it is 0, without a branch.</summary>
    public static void CSwap(ref Field51 a, ref Field51 b, ulong bit)
    {
        ulong mask = 0UL - bit;
        ulong x0 = mask & (a.L0 ^ b.L0);
        ulong x1 = mask & (a.L1 ^ b.L1);
        ulong x2 = mask & (a.L2 ^ b.L2);
        ulong x3 = mask & (a.L3 ^ b.L3);
        ulong x4 = mask & (a.L4 ^ b.L4);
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
    }

    /// <summary>Replaces a with b when bit is 1, without a branch.</summary>
    public static void CMove(ref Field51 a, in Field51 b, ulong bit)
    {
        ulong mask = 0UL - bit;
        a.L0 ^= mask & (a.L0 ^ b.L0);
        a.L1 ^= mask & (a.L1 ^ b.L1);
        a.L2 ^= mask & (a.L2 ^ b.L2);
        a.L3 ^= mask & (a.L3 ^ b.L3);
        a.L4 ^= mask & (a.L4 ^ b.L4);
    }

    /// <summary>Reads 32 little-endian bytes, ignoring bit 255.</summary>
    public static Field51 FromBytes(ReadOnlySpan<byte> bytes)
    {
        Field51 r;
        r.L0 = BinaryPrimitives.ReadUInt64LittleEndian(bytes) & Mask;
        r.L1 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[6..]) >> 3) & Mask;
        r.L2 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[12..]) >> 6) & Mask;
        r.L3 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[19..]) >> 1) & Mask;
        r.L4 = (BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]) >> 12) & Mask;
        return r;
    }

    /// <summary>Writes the canonical 32 little-endian bytes; the final reduction has no branch.</summary>
    public static void ToBytes(in Field51 a, Span<byte> bytes)
    {
        ulong t0 = a.L0,
            t1 = a.L1,
            t2 = a.L2,
            t3 = a.L3,
            t4 = a.L4;

        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4);
        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4);

        // The value is now below 2^255. Adding 19 and folding maps [p, 2^255) to [0, 19) and leaves the rest
        // offset by 19; adding 2^255 - 19 and dropping bit 255 removes the offset.
        t0 += 19;
        CarryFold(ref t0, ref t1, ref t2, ref t3, ref t4);

        t0 += Mask - 18;
        t1 += Mask;
        t2 += Mask;
        t3 += Mask;
        t4 += Mask;

        t1 += t0 >> 51;
        t0 &= Mask;
        t2 += t1 >> 51;
        t1 &= Mask;
        t3 += t2 >> 51;
        t2 &= Mask;
        t4 += t3 >> 51;
        t3 &= Mask;
        t4 &= Mask;

        BinaryPrimitives.WriteUInt64LittleEndian(bytes, t0 | (t1 << 51));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], (t1 >> 13) | (t2 << 38));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], (t2 >> 26) | (t3 << 25));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[24..], (t3 >> 39) | (t4 << 12));
    }

    private static Field51 SquareTimes(Field51 a, int count)
    {
        for (int i = 0; i < count; i++)
        {
            a = Square(a);
        }

        return a;
    }

    // Returns a^(2^250 - 1) and a^11, the shared part of both exponentiations.
    private static Field51 Pow250(in Field51 a, out Field51 a11)
    {
        Field51 a2 = Square(a);
        Field51 a9 = Mul(SquareTimes(a2, 2), a);
        a11 = Mul(a9, a2);
        Field51 e5 = Mul(Square(a11), a9);
        Field51 e10 = Mul(SquareTimes(e5, 5), e5);
        Field51 e20 = Mul(SquareTimes(e10, 10), e10);
        Field51 e40 = Mul(SquareTimes(e20, 20), e20);
        Field51 e50 = Mul(SquareTimes(e40, 10), e10);
        Field51 e100 = Mul(SquareTimes(e50, 50), e50);
        Field51 e200 = Mul(SquareTimes(e100, 100), e100);
        return Mul(SquareTimes(e200, 50), e50);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CarryFold(ref ulong t0, ref ulong t1, ref ulong t2, ref ulong t3, ref ulong t4)
    {
        t1 += t0 >> 51;
        t0 &= Mask;
        t2 += t1 >> 51;
        t1 &= Mask;
        t3 += t2 >> 51;
        t2 &= Mask;
        t4 += t3 >> 51;
        t3 &= Mask;
        t0 += 19 * (t4 >> 51);
        t4 &= Mask;
    }

    // Carries five 128-bit column sums into limbs. A column's carry can exceed 64 bits, so it stays 128 bits wide.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Field51 Carry(
        ulong h0,
        ulong l0,
        ulong h1,
        ulong l1,
        ulong h2,
        ulong l2,
        ulong h3,
        ulong l3,
        ulong h4,
        ulong l4
    )
    {
        Field51 r;
        r.L0 = l0 & Mask;
        AddShifted(ref h1, ref l1, h0, l0);
        r.L1 = l1 & Mask;
        AddShifted(ref h2, ref l2, h1, l1);
        r.L2 = l2 & Mask;
        AddShifted(ref h3, ref l3, h2, l2);
        r.L3 = l3 & Mask;
        AddShifted(ref h4, ref l4, h3, l3);
        r.L4 = l4 & Mask;

        // The top carry is below 2^64 / 19 for every input the type's bounds allow.
        ulong top = (l4 >> 51) | (h4 << 13);
        r.L0 += top * 19;
        r.L1 += r.L0 >> 51;
        r.L0 &= Mask;
        return r;
    }

    // (h, l) += (fromHigh, fromLow) >> 51
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddShifted(ref ulong h, ref ulong l, ulong fromHigh, ulong fromLow)
    {
        ulong low = (fromLow >> 51) | (fromHigh << 13);
        ulong high = fromHigh >> 51;
        l += low;
        h += high + (l < low ? 1UL : 0UL);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MulAdd(ref ulong h, ref ulong l, ulong a, ulong b)
    {
        Wide(a, b, out ulong high, out ulong low);
        l += low;
        h += high + (l < low ? 1UL : 0UL);
    }

    // The 64 x 64 -> 128 product, in the form the build's Wide property selects.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Wide(ulong a, ulong b, out ulong high, out ulong low)
    {
#if WIDE_UINT128
        UInt128 product = (UInt128)a * b;
        high = (ulong)(product >> 64);
        low = (ulong)product;
#elif WIDE_BMI2
        if (Bmi2.X64.IsSupported)
        {
            unsafe
            {
                ulong lowPart;
                high = Bmi2.X64.MultiplyNoFlags(a, b, &lowPart);
                low = lowPart;
            }
        }
        else
        {
            high = Math.BigMul(a, b, out low);
        }
#else
        high = Math.BigMul(a, b, out low);
#endif
    }
}
