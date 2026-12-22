using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// An element of the field of integers modulo p = 2^255 - 19, which X25519 and Ed25519 share. Its ten limbs hold 26 and 25
// bits in turn, so every sum of products fits 64 bits: a wider product would be a call in a NativeAOT build that names no
// instruction set. A value has many limb forms and one encoding, the one ToBytes writes.
//
// Limbs are carried after a product and not after a sum. A carried element has even limbs below 2^26 + 2^13 and odd ones
// below 2^25 + 2^13, and an operation is exact while the limbs stay within these multiples of them:
// - FromBytes, Neg and every product and power return a carried element;
// - Add returns the sum of its operands' multiples, and Sub two more than its first operand's;
// - the second operand of Sub and the operand of Neg are carried;
// - every other operand may reach five times a carried element.
//
// The result of an operation may be one of its operands. No member lets a limb decide a branch, an index or a division, so
// each may be given a secret, and each clears the elements it made on the way.
internal struct Field25519
{
    private const int LimbCount = 10;
    private const uint Mask26 = (1U << 26) - 1;
    private const uint Mask25 = (1U << 25) - 1;

    // The limbs of 2p, which keep a difference from falling below zero.
    private const uint TwoPFirst = 2 * (Mask26 - 18);
    private const uint TwoPEven = 2 * Mask26;
    private const uint TwoPOdd = 2 * Mask25;

    // The element is L0 + 2^26 L1 + 2^51 L2 + 2^77 L3 + 2^102 L4 + 2^128 L5 + 2^153 L6 + 2^179 L7 + 2^204 L8 + 2^230 L9.
    public uint L0;
    public uint L1;
    public uint L2;
    public uint L3;
    public uint L4;
    public uint L5;
    public uint L6;
    public uint L7;
    public uint L8;
    public uint L9;

    public static Field25519 One => new() { L0 = 1 };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Add(in Field25519 a, in Field25519 b, out Field25519 r)
    {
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
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sub(in Field25519 a, in Field25519 b, out Field25519 r)
    {
        r.L0 = a.L0 + TwoPFirst - b.L0;
        r.L1 = a.L1 + TwoPOdd - b.L1;
        r.L2 = a.L2 + TwoPEven - b.L2;
        r.L3 = a.L3 + TwoPOdd - b.L3;
        r.L4 = a.L4 + TwoPEven - b.L4;
        r.L5 = a.L5 + TwoPOdd - b.L5;
        r.L6 = a.L6 + TwoPEven - b.L6;
        r.L7 = a.L7 + TwoPOdd - b.L7;
        r.L8 = a.L8 + TwoPEven - b.L8;
        r.L9 = a.L9 + TwoPOdd - b.L9;
    }

    public static void Neg(in Field25519 a, out Field25519 r)
    {
        Sub(default, a, out r);
        Fold(ref r);
    }

    // The product of limbs i and j belongs to column i + j. It counts twice when both are odd, because the place of an odd limb
    // is rounded up from a multiple of 25.5 bits, and 19 times from column 10 on, which returns to column 0 as 2^255 = 19 modulo
    // p. In the sums d is a limb of a doubled and n a limb of b times 19.
    public static void Mul(in Field25519 a, in Field25519 b, out Field25519 r)
    {
        ulong a0 = a.L0;
        ulong a1 = a.L1;
        ulong a2 = a.L2;
        ulong a3 = a.L3;
        ulong a4 = a.L4;
        ulong a5 = a.L5;
        ulong a6 = a.L6;
        ulong a7 = a.L7;
        ulong a8 = a.L8;
        ulong a9 = a.L9;
        ulong d1 = 2 * a1;
        ulong d3 = 2 * a3;
        ulong d5 = 2 * a5;
        ulong d7 = 2 * a7;
        ulong d9 = 2 * a9;
        ulong b0 = b.L0;
        ulong b1 = b.L1;
        ulong b2 = b.L2;
        ulong b3 = b.L3;
        ulong b4 = b.L4;
        ulong b5 = b.L5;
        ulong b6 = b.L6;
        ulong b7 = b.L7;
        ulong b8 = b.L8;
        ulong b9 = b.L9;
        ulong n1 = 19 * b1;
        ulong n2 = 19 * b2;
        ulong n3 = 19 * b3;
        ulong n4 = 19 * b4;
        ulong n5 = 19 * b5;
        ulong n6 = 19 * b6;
        ulong n7 = 19 * b7;
        ulong n8 = 19 * b8;
        ulong n9 = 19 * b9;

        ulong c0 = a0 * b0 + d1 * n9 + a2 * n8 + d3 * n7 + a4 * n6 + d5 * n5 + a6 * n4 + d7 * n3 + a8 * n2 + d9 * n1;
        ulong c1 = a0 * b1 + a1 * b0 + a2 * n9 + a3 * n8 + a4 * n7 + a5 * n6 + a6 * n5 + a7 * n4 + a8 * n3 + a9 * n2;
        ulong c2 = a0 * b2 + d1 * b1 + a2 * b0 + d3 * n9 + a4 * n8 + d5 * n7 + a6 * n6 + d7 * n5 + a8 * n4 + d9 * n3;
        ulong c3 = a0 * b3 + a1 * b2 + a2 * b1 + a3 * b0 + a4 * n9 + a5 * n8 + a6 * n7 + a7 * n6 + a8 * n5 + a9 * n4;
        ulong c4 = a0 * b4 + d1 * b3 + a2 * b2 + d3 * b1 + a4 * b0 + d5 * n9 + a6 * n8 + d7 * n7 + a8 * n6 + d9 * n5;
        ulong c5 = a0 * b5 + a1 * b4 + a2 * b3 + a3 * b2 + a4 * b1 + a5 * b0 + a6 * n9 + a7 * n8 + a8 * n7 + a9 * n6;
        ulong c6 = a0 * b6 + d1 * b5 + a2 * b4 + d3 * b3 + a4 * b2 + d5 * b1 + a6 * b0 + d7 * n9 + a8 * n8 + d9 * n7;
        ulong c7 = a0 * b7 + a1 * b6 + a2 * b5 + a3 * b4 + a4 * b3 + a5 * b2 + a6 * b1 + a7 * b0 + a8 * n9 + a9 * n8;
        ulong c8 = a0 * b8 + d1 * b7 + a2 * b6 + d3 * b5 + a4 * b4 + d5 * b3 + a6 * b2 + d7 * b1 + a8 * b0 + d9 * n9;
        ulong c9 = a0 * b9 + a1 * b8 + a2 * b7 + a3 * b6 + a4 * b5 + a5 * b4 + a6 * b3 + a7 * b2 + a8 * b1 + a9 * b0;
        Carry(c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, out r);
    }

    // The sums of Mul with b = a, where the products of two different limbs come in equal pairs. Here n is a limb times 19, or
    // times 38 when it is odd: its products in a returning column all count twice.
    public static void Square(in Field25519 a, out Field25519 r)
    {
        ulong a0 = a.L0;
        ulong a1 = a.L1;
        ulong a2 = a.L2;
        ulong a3 = a.L3;
        ulong a4 = a.L4;
        ulong a5 = a.L5;
        ulong a6 = a.L6;
        ulong a7 = a.L7;
        ulong a8 = a.L8;
        ulong a9 = a.L9;
        ulong d0 = 2 * a0;
        ulong d1 = 2 * a1;
        ulong d2 = 2 * a2;
        ulong d3 = 2 * a3;
        ulong d4 = 2 * a4;
        ulong d5 = 2 * a5;
        ulong d6 = 2 * a6;
        ulong d7 = 2 * a7;
        ulong n5 = 38 * a5;
        ulong n6 = 19 * a6;
        ulong n7 = 38 * a7;
        ulong n8 = 19 * a8;
        ulong n9 = 38 * a9;

        ulong c0 = a0 * a0 + d1 * n9 + d2 * n8 + d3 * n7 + d4 * n6 + a5 * n5;
        ulong c1 = d0 * a1 + a2 * n9 + d3 * n8 + a4 * n7 + d5 * n6;
        ulong c2 = d0 * a2 + d1 * a1 + d3 * n9 + d4 * n8 + d5 * n7 + a6 * n6;
        ulong c3 = d0 * a3 + d1 * a2 + a4 * n9 + d5 * n8 + a6 * n7;
        ulong c4 = d0 * a4 + d1 * d3 + a2 * a2 + d5 * n9 + d6 * n8 + a7 * n7;
        ulong c5 = d0 * a5 + d1 * a4 + d2 * a3 + a6 * n9 + d7 * n8;
        ulong c6 = d0 * a6 + d1 * d5 + d2 * a4 + d3 * a3 + d7 * n9 + a8 * n8;
        ulong c7 = d0 * a7 + d1 * a6 + d2 * a5 + d3 * a4 + a8 * n9;
        ulong c8 = d0 * a8 + d1 * d7 + d2 * a6 + d3 * d5 + a4 * a4 + a9 * n9;
        ulong c9 = d0 * a9 + d1 * a8 + d2 * a7 + d3 * a6 + d4 * a5;
        Carry(c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, out r);
    }

    // a^(2^count).
    public static void SquareTimes(in Field25519 a, int count, out Field25519 r)
    {
        r = a;
        for (int i = 0; i < count; i++)
        {
            Square(r, out r);
        }
    }

    // The multiplication by (A - 2) / 4, with the A of Curve25519's equation, in a step of X25519's ladder.
    public static void Mul121665(in Field25519 a, out Field25519 r)
    {
        const ulong Factor = 121665;
        Carry(
            a.L0 * Factor,
            a.L1 * Factor,
            a.L2 * Factor,
            a.L3 * Factor,
            a.L4 * Factor,
            a.L5 * Factor,
            a.L6 * Factor,
            a.L7 * Factor,
            a.L8 * Factor,
            a.L9 * Factor,
            out r
        );
    }

    // a^(p - 2), which is 1 / a, and zero for zero.
    public static void Invert(in Field25519 a, out Field25519 r)
    {
        PowOnes(a, out r, out Field25519 a11);
        SquareTimes(r, 5, out r);
        Mul(r, a11, out r);
        Clear(ref a11);
    }

    // a^((p - 5) / 8), from which decoding an Ed25519 point takes a square root.
    public static void PowP58(in Field25519 a, out Field25519 r)
    {
        PowOnes(a, out Field25519 ones, out Field25519 a11);
        SquareTimes(ones, 2, out ones);
        Mul(ones, a, out r);
        Clear(ref ones);
        Clear(ref a11);
    }

    // Swaps the two elements when swap is 1 and leaves them when it is 0. The limbs are only moved here, so they go in pairs.
    public static void CSwap(ref Field25519 a, ref Field25519 b, uint swap)
    {
        ulong mask = 0UL - swap;
        Span<ulong> x = MemoryMarshal.Cast<uint, ulong>(MemoryMarshal.CreateSpan(ref a.L0, LimbCount));
        Span<ulong> y = MemoryMarshal.Cast<uint, ulong>(MemoryMarshal.CreateSpan(ref b.L0, LimbCount));
        ulong t0 = mask & (x[0] ^ y[0]);
        ulong t1 = mask & (x[1] ^ y[1]);
        ulong t2 = mask & (x[2] ^ y[2]);
        ulong t3 = mask & (x[3] ^ y[3]);
        ulong t4 = mask & (x[4] ^ y[4]);
        x[0] ^= t0;
        y[0] ^= t0;
        x[1] ^= t1;
        y[1] ^= t1;
        x[2] ^= t2;
        y[2] ^= t2;
        x[3] ^= t3;
        y[3] ^= t3;
        x[4] ^= t4;
        y[4] ^= t4;
    }

    // Copies b over a when move is 1 and leaves a when it is 0.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CMove(ref Field25519 a, in Field25519 b, uint move)
    {
        ulong mask = 0UL - move;
        Span<ulong> to = MemoryMarshal.Cast<uint, ulong>(MemoryMarshal.CreateSpan(ref a.L0, LimbCount));
        ReadOnlySpan<ulong> from = MemoryMarshal.Cast<uint, ulong>(MemoryMarshal.CreateReadOnlySpan(in b.L0, LimbCount));
        to[0] ^= mask & (to[0] ^ from[0]);
        to[1] ^= mask & (to[1] ^ from[1]);
        to[2] ^= mask & (to[2] ^ from[2]);
        to[3] ^= mask & (to[3] ^ from[3]);
        to[4] ^= mask & (to[4] ^ from[4]);
    }

    // 1 for zero and 0 for every other value.
    public static uint IsZero(in Field25519 a)
    {
        Normalize(a, out Field25519 r);
        uint bits = r.L0 | r.L1 | r.L2 | r.L3 | r.L4 | r.L5 | r.L6 | r.L7 | r.L8 | r.L9;
        Clear(ref r);
        return (bits - 1) >> 31;
    }

    // The sign RFC 8032 section 5.1.2 gives a coordinate: 1 when the value between 0 and p - 1 is odd.
    public static uint IsNegative(in Field25519 a)
    {
        Normalize(a, out Field25519 r);
        uint sign = r.L0 & 1;
        Clear(ref r);
        return sign;
    }

    // Reads 32 little-endian bytes without their top bit. A value from p up stands for the one p below it.
    public static void FromBytes(ReadOnlySpan<byte> bytes, out Field25519 r)
    {
        // Five slices of 51 bits, each of them an even limb below an odd one.
        ulong s0 = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        ulong s1 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[6..]) >> 3;
        ulong s2 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[12..]) >> 6;
        ulong s3 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[19..]) >> 1;
        ulong s4 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]) >> 12;
        r.L0 = (uint)s0 & Mask26;
        r.L1 = (uint)(s0 >> 26) & Mask25;
        r.L2 = (uint)s1 & Mask26;
        r.L3 = (uint)(s1 >> 26) & Mask25;
        r.L4 = (uint)s2 & Mask26;
        r.L5 = (uint)(s2 >> 26) & Mask25;
        r.L6 = (uint)s3 & Mask26;
        r.L7 = (uint)(s3 >> 26) & Mask25;
        r.L8 = (uint)s4 & Mask26;
        r.L9 = (uint)(s4 >> 26) & Mask25;
    }

    // Writes the value between 0 and p - 1 as 32 little-endian bytes.
    public static void ToBytes(in Field25519 a, Span<byte> bytes)
    {
        Normalize(a, out Field25519 r);
        ulong s0 = r.L0 | ((ulong)r.L1 << 26);
        ulong s1 = r.L2 | ((ulong)r.L3 << 26);
        ulong s2 = r.L4 | ((ulong)r.L5 << 26);
        ulong s3 = r.L6 | ((ulong)r.L7 << 26);
        ulong s4 = r.L8 | ((ulong)r.L9 << 26);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, s0 | (s1 << 51));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], (s1 >> 13) | (s2 << 38));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], (s2 >> 26) | (s3 << 25));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[24..], (s3 >> 39) | (s4 << 12));
        Clear(ref r);
    }

    public static void Clear(ref Field25519 a) =>
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Field25519>(ref a)));

    // a^11, and a^(2^250 - 1), from which both long powers continue. Its exponent is 250 ones, and the numbers below count the
    // ones a power has.
    private static void PowOnes(in Field25519 a, out Field25519 ones, out Field25519 a11)
    {
        Square(a, out Field25519 x); // a^2
        SquareTimes(x, 2, out Field25519 t);
        Mul(t, a, out Field25519 y); // a^9
        Mul(y, x, out a11);
        Square(a11, out t);
        Mul(t, y, out x); // 5
        SquareTimes(x, 5, out t);
        Mul(t, x, out x); // 10
        SquareTimes(x, 10, out t);
        Mul(t, x, out y); // 20
        SquareTimes(y, 20, out t);
        Mul(t, y, out t); // 40
        SquareTimes(t, 10, out t);
        Mul(t, x, out x); // 50
        SquareTimes(x, 50, out t);
        Mul(t, x, out y); // 100
        SquareTimes(y, 100, out t);
        Mul(t, y, out t); // 200
        SquareTimes(t, 50, out t);
        Mul(t, x, out ones); // 250
        Clear(ref x);
        Clear(ref y);
        Clear(ref t);
    }

    // Makes a carried element of ten sums of products. What the last one holds above bit 255 goes into the first limb 19 times,
    // and what that limb cannot keep into the second, which is what the bound of a carried element leaves room for.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Carry(
        ulong c0,
        ulong c1,
        ulong c2,
        ulong c3,
        ulong c4,
        ulong c5,
        ulong c6,
        ulong c7,
        ulong c8,
        ulong c9,
        out Field25519 r
    )
    {
        c1 += c0 >> 26;
        c2 += c1 >> 25;
        c3 += c2 >> 26;
        c4 += c3 >> 25;
        c5 += c4 >> 26;
        c6 += c5 >> 25;
        c7 += c6 >> 26;
        c8 += c7 >> 25;
        c9 += c8 >> 26;
        ulong first = (c0 & Mask26) + 19 * (c9 >> 25);
        r.L0 = (uint)first & Mask26;
        r.L1 = ((uint)c1 & Mask25) + (uint)(first >> 26);
        r.L2 = (uint)c2 & Mask26;
        r.L3 = (uint)c3 & Mask25;
        r.L4 = (uint)c4 & Mask26;
        r.L5 = (uint)c5 & Mask25;
        r.L6 = (uint)c6 & Mask26;
        r.L7 = (uint)c7 & Mask25;
        r.L8 = (uint)c8 & Mask26;
        r.L9 = (uint)c9 & Mask25;
    }

    // The limb form of the encoding: the value between 0 and p - 1 with every limb within its width.
    private static void Normalize(in Field25519 a, out Field25519 r)
    {
        // Less than 2^255 + 2^7 is left, so the value or the value less p is the one below p. It is p or more exactly when adding
        // 19 carries out of bit 255, and that sum without its carry is then the value less p.
        r = a;
        Fold(ref r);
        uint carry = (r.L0 + 19) >> 26;
        carry = (r.L1 + carry) >> 25;
        carry = (r.L2 + carry) >> 26;
        carry = (r.L3 + carry) >> 25;
        carry = (r.L4 + carry) >> 26;
        carry = (r.L5 + carry) >> 25;
        carry = (r.L6 + carry) >> 26;
        carry = (r.L7 + carry) >> 25;
        carry = (r.L8 + carry) >> 26;
        carry = (r.L9 + carry) >> 25;
        r.L0 += 19 * carry;
        CarryOut(ref r);
    }

    // Moves what each limb holds above its width into the next one, and from the last limb back into the first times 19.
    private static void Fold(ref Field25519 r)
    {
        uint carry = CarryOut(ref r);
        r.L0 += 19 * carry;
    }

    // Moves what each limb holds above its width into the next one, and returns what the last one holds above bit 255.
    private static uint CarryOut(ref Field25519 r)
    {
        r.L1 += r.L0 >> 26;
        r.L0 &= Mask26;
        r.L2 += r.L1 >> 25;
        r.L1 &= Mask25;
        r.L3 += r.L2 >> 26;
        r.L2 &= Mask26;
        r.L4 += r.L3 >> 25;
        r.L3 &= Mask25;
        r.L5 += r.L4 >> 26;
        r.L4 &= Mask26;
        r.L6 += r.L5 >> 25;
        r.L5 &= Mask25;
        r.L7 += r.L6 >> 26;
        r.L6 &= Mask26;
        r.L8 += r.L7 >> 25;
        r.L7 &= Mask25;
        r.L9 += r.L8 >> 26;
        r.L8 &= Mask26;
        uint carry = r.L9 >> 25;
        r.L9 &= Mask25;
        return carry;
    }
}
