using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// Integers modulo L = 2^252 + 27742317777372353535851937790883648493, the order of Ed25519's base point, as eight limbs of 32
// bits, the lowest first. The product of two limbs and two limbs more fit 64 bits, so a carry is a shift, and no operation
// needs a comparison or a wider product. A scalar may be secret everywhere but in the two members that say otherwise.
internal static class Ed25519Scalar
{
    public const int LimbCount = 8;

    private static ReadOnlySpan<uint> Order =>
        [0x5CF5D3ED, 0x5812631A, 0xA2F79CD6, 0x14DEF9DE, 0x00000000, 0x00000000, 0x00000000, 0x10000000];

    // 2^512 / L, rounded down.
    private static ReadOnlySpan<uint> Reciprocal =>
        [0x0A2C131B, 0xED9CE5A3, 0x086329A7, 0x2106215D, 0xFFFFFFEB, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0x0000000F];

    // 1 / 2 and (2^256 - 1) / 2 modulo L.
    private static ReadOnlySpan<uint> Half =>
        [0x2E7AE9F7, 0x2C09318D, 0x517BCE6B, 0x0A6F7CEF, 0x00000000, 0x00000000, 0x00000000, 0x08000000];

    private static ReadOnlySpan<uint> HalfOfAllPlaces =>
        [0x46CC4A8E, 0x6B7618BA, 0x39BEE7B8, 0x6377ADFA, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0x07FFFFFF];

    // Reads 32 little-endian bytes as they are, reduced or not.
    public static void Read(ReadOnlySpan<byte> bytes, Span<uint> scalar)
    {
        for (int i = 0; i < LimbCount; i++)
        {
            scalar[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(4 * i)..]);
        }
    }

    public static void Write(ReadOnlySpan<uint> scalar, Span<byte> bytes)
    {
        for (int i = 0; i < LimbCount; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[(4 * i)..], scalar[i]);
        }
    }

    // The 64 little-endian bytes of a hash modulo L.
    public static void Reduce(ReadOnlySpan<byte> hash, Span<uint> scalar)
    {
        Span<uint> wide = stackalloc uint[2 * LimbCount];
        Read(hash[..32], wide);
        Read(hash[32..], wide[LimbCount..]);
        Reduce(wide, scalar);
        Clear(wide);
    }

    // a * b + c modulo L, for any three values of eight limbs.
    public static void MultiplyAdd(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, ReadOnlySpan<uint> c, Span<uint> scalar)
    {
        Span<uint> wide = stackalloc uint[2 * LimbCount];
        MultiplyAddWide(a, b, c, wide);
        Reduce(wide, scalar);
        Clear(wide);
    }

    // Whether a value is below L. The time depends on it: for public values only.
    public static bool IsReduced(ReadOnlySpan<uint> scalar)
    {
        for (int i = LimbCount - 1; i >= 0; i--)
        {
            if (scalar[i] != Order[i])
            {
                return scalar[i] < Order[i];
            }
        }

        return false;
    }

    // The scalar modulo L as a sum of all the powers 2^0 to 2^255, each added where its bit of the result is set and subtracted
    // where it is clear, so that no power is left out. The sum is 2 * bits - (2^256 - 1), which gives the bits.
    public static void ToSignedBits(ReadOnlySpan<uint> scalar, Span<uint> bits) =>
        MultiplyAdd(scalar, Half, HalfOfAllPlaces, bits);

    // The scalar as a sum of digits[i] * 2^i with 256 digits, each zero or odd and between -15 and 15, of which any five in a
    // row hold at most one that is not zero. The scalar is below L, and the time depends on it: for public values only.
    public static void ToNonAdjacentForm(ReadOnlySpan<uint> scalar, Span<sbyte> digits)
    {
        const int Width = 5;
        digits.Clear();
        uint carry = 0;
        int place = 0;
        while (place < digits.Length)
        {
            int limb = place >> 5;
            ulong bits = scalar[limb] | (limb + 1 < LimbCount ? (ulong)scalar[limb + 1] << 32 : 0);
            uint window = carry + ((uint)(bits >> (place & 31)) & ((1U << Width) - 1));
            if ((window & 1) == 0)
            {
                place++;
                continue;
            }

            // A window in the upper half becomes a negative digit and one more in the place above the window.
            carry = window >> (Width - 1);
            digits[place] = (sbyte)((int)window - (int)(carry << Width));
            place += Width;
        }
    }

    // Barrett's reduction of 16 limbs (Handbook of Applied Cryptography, algorithm 14.42, with limbs for digits). The estimate of
    // the quotient is at most one too small: what the rounded value and the rounded reciprocal leave out of it is less than
    // 1/4, and rounding the estimate itself takes less than 1.
    private static void Reduce(ReadOnlySpan<uint> wide, Span<uint> scalar)
    {
        Span<uint> estimate = stackalloc uint[18];
        MultiplyAddWide(wide[7..], Reciprocal, [], estimate);
        Span<uint> multiple = stackalloc uint[17];
        MultiplyAddWide(estimate[9..], Order, [], multiple);

        // What remains is below 2L, so eight limbs hold it. A mask chooses between it and it less L.
        Span<uint> remainder = stackalloc uint[LimbCount];
        Subtract(wide, multiple, remainder);
        Span<uint> lessOrder = stackalloc uint[LimbCount];
        uint isBelowOrder = Subtract(remainder, Order, lessOrder);
        uint keep = 0U - isBelowOrder;
        for (int i = 0; i < LimbCount; i++)
        {
            scalar[i] = (remainder[i] & keep) | (lessOrder[i] & ~keep);
        }

        Clear(estimate);
        Clear(multiple);
        Clear(remainder);
        Clear(lessOrder);
    }

    // a - b in as many of the lowest limbs as the difference has. Returns the borrow, which is 1 when a is below b there.
    private static uint Subtract(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, Span<uint> difference)
    {
        ulong borrow = 0;
        for (int i = 0; i < difference.Length; i++)
        {
            ulong limb = (ulong)a[i] - b[i] - borrow;
            difference[i] = (uint)limb;
            borrow = limb >> 63;
        }

        return (uint)borrow;
    }

    // a * b + c in as many limbs as a and b have together. c has no more than b.
    private static void MultiplyAddWide(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, ReadOnlySpan<uint> c, Span<uint> result)
    {
        result.Clear();
        c.CopyTo(result);
        for (int i = 0; i < a.Length; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < b.Length; j++)
            {
                carry += (ulong)a[i] * b[j] + result[i + j];
                result[i + j] = (uint)carry;
                carry >>= 32;
            }

            result[i + b.Length] = (uint)carry;
        }
    }

    private static void Clear(Span<uint> limbs) => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(limbs));
}
