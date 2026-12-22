using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// Modular exponentiation for finite-field Diffie-Hellman: Montgomery multiplication on 64-bit limbs, lowest first, for any
// odd modulus, because a server may name a group of its own. The platform has only BigInteger.ModPow, whose time depends on
// the exponent. Here the exponent is secret, and so is everything computed from it: no branch, index or division depends
// on either, so the time taken tells the sizes of the numbers and nothing more. The modulus is public.
internal static class ModularExponentiation
{
    public const int MinModulusBits = 1024;
    public const int MaxModulusBits = 8192;

    private const int LimbBits = 64;
    private const int LimbBytes = sizeof(ulong);

    // The exponent is read four bits at a time, two windows to a byte. Five bits would save next to nothing at the lengths
    // Diffie-Hellman uses and double the table.
    private const int WindowBits = 4;
    private const int WindowValues = 1 << WindowBits;

    // Writes value ^ exponent mod modulus. The numbers are big-endian. The value may be shorter than the modulus and need
    // not be below it; the result is as long as the modulus. The exponent's length shows in the time, so a caller keeps its
    // leading zeros.
    public static void Compute(
        ReadOnlySpan<byte> value,
        ReadOnlySpan<byte> exponent,
        ReadOnlySpan<byte> modulus,
        Span<byte> result
    )
    {
        // The length is checked before it is multiplied: eight times 2^29 bytes is 0 in 32 bits.
        int bits =
            modulus.Length is 0 or > MaxModulusBits / 8 || modulus[0] == 0
                ? 0
                : (8 * modulus.Length) - byte.LeadingZeroCount(modulus[0]);
        if (bits < MinModulusBits || (modulus[^1] & 1) == 0)
        {
            throw new ArgumentException(
                "The modulus must be odd, have 1,024 to 8,192 bits and start with no zero byte.",
                nameof(modulus)
            );
        }

        if (value.Length > modulus.Length)
        {
            throw new ArgumentException("The value must not be longer than the modulus.", nameof(value));
        }

        if (result.Length != modulus.Length)
        {
            throw new ArgumentException("The result must be as long as the modulus.", nameof(result));
        }

        // At most 20 KiB, on the stack because the garbage collector may leave copies of a heap array behind.
        int limbs = (bits + LimbBits - 1) / LimbBits;
        Span<ulong> memory = stackalloc ulong[(WindowValues + 4) * limbs];
        try
        {
            var ring = new Ring(modulus, memory[..limbs], memory.Slice(limbs, limbs));
            Span<ulong> power = memory.Slice(2 * limbs, limbs);
            Span<ulong> factor = memory.Slice(3 * limbs, limbs);
            Span<ulong> powers = memory[(4 * limbs)..];
            Tabulate(in ring, value, powers, factor);

            powers[..limbs].CopyTo(power);
            foreach (byte windows in exponent)
            {
                Append(in ring, (uint)windows >> WindowBits, powers, power, factor);
                Append(in ring, (uint)windows & (WindowValues - 1), powers, power, factor);
            }

            // Multiplying by a plain one takes the factor R out again.
            factor.Clear();
            factor[0] = 1;
            ring.Multiply(power, factor, power);
            Store(power, result);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(memory));
        }
    }

    // Writes value ^ 0 to value ^ 15, one after the other, in the ring's form.
    private static void Tabulate(in Ring ring, ReadOnlySpan<byte> value, Span<ulong> powers, Span<ulong> square)
    {
        int limbs = square.Length;
        Span<ulong> one = powers[..limbs];
        ring.SetOne(one);

        // R * R, which brings a number into the ring's form: 2^limbs by doubling, then squared until it is 2^(64 * limbs).
        one.CopyTo(square);
        for (int i = 0; i < limbs; i++)
        {
            ring.Double(square);
        }

        for (int i = 1; i < LimbBits; i *= 2)
        {
            ring.Multiply(square, square, square);
        }

        Span<ulong> first = powers.Slice(limbs, limbs);
        Load(value, first);
        ring.Multiply(first, square, first);
        for (int i = 2; i < WindowValues; i++)
        {
            ring.Multiply(powers.Slice((i - 1) * limbs, limbs), first, powers.Slice(i * limbs, limbs));
        }
    }

    // Appends a window to the exponent the power has so far. A window of zero multiplies by one all the same.
    private static void Append(in Ring ring, uint window, ReadOnlySpan<ulong> powers, Span<ulong> power, Span<ulong> factor)
    {
        for (int i = 0; i < WindowBits; i++)
        {
            ring.Multiply(power, power, power);
        }

        Select(powers, window, factor);
        ring.Multiply(power, factor, power);
    }

    // Copies the power the window names. Every one is read, so the addresses do not tell which it was.
    private static void Select(ReadOnlySpan<ulong> powers, uint window, Span<ulong> selected)
    {
        selected.Clear();
        for (uint index = 0; index < WindowValues; index++)
        {
            // All ones for the window's own index, zero for the others.
            ulong mask = 0 - (((ulong)(index ^ window) - 1) >> 63);
            ReadOnlySpan<ulong> power = powers.Slice((int)index * selected.Length, selected.Length);
            for (int i = 0; i < selected.Length; i++)
            {
                selected[i] |= power[i] & mask;
            }
        }
    }

    private static void Load(ReadOnlySpan<byte> bytes, Span<ulong> number)
    {
        number.Clear();
        for (int i = 0; i < bytes.Length; i++)
        {
            number[i / LimbBytes] |= (ulong)bytes[^(i + 1)] << (8 * (i % LimbBytes));
        }
    }

    private static void Store(ReadOnlySpan<ulong> number, Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[^(i + 1)] = (byte)(number[i / LimbBytes] >> (8 * (i % LimbBytes)));
        }
    }

    // The numbers below an odd modulus, each kept as x * R mod modulus with R = 2^(64 * limbs).
    private readonly ref struct Ring
    {
        private readonly ReadOnlySpan<ulong> _modulus;
        private readonly Span<ulong> _quotient;

        // -1 / modulus mod 2^64.
        private readonly ulong _negativeInverse;

        // The two spans are the ring's memory, each as long as the modulus in limbs.
        public Ring(ReadOnlySpan<byte> modulus, Span<ulong> number, Span<ulong> quotient)
        {
            Load(modulus, number);
            _modulus = number;
            _quotient = quotient;

            // An odd number is its own inverse modulo 8, and a step doubles the bits that are right: 3, 6, 12, 24, 48, 96.
            ulong inverse = number[0];
            for (int bits = 3; bits < LimbBits; bits *= 2)
            {
                inverse *= 2 - (number[0] * inverse);
            }

            _negativeInverse = 0 - inverse;
        }

        // Writes R mod modulus, the form of one, by doubling the highest power of two below the modulus until it is R.
        public void SetOne(Span<ulong> number)
        {
            int spare = BitOperations.LeadingZeroCount(_modulus[^1]);
            number.Clear();
            number[^1] = 1UL << (LimbBits - 1 - spare);
            for (int i = 0; i <= spare; i++)
            {
                Double(number);
            }
        }

        public void Double(Span<ulong> number)
        {
            ulong carry = 0;
            for (int i = 0; i < number.Length; i++)
            {
                ulong limb = number[i];
                number[i] = (limb << 1) | carry;
                carry = limb >> (LimbBits - 1);
            }

            Reduce(number, carry);
        }

        // product = left * right / R mod modulus, for a left below R and a right below the modulus. The columns of the
        // product are summed together with those of the multiple of the modulus that makes the lower half vanish. A column
        // reads no limb below the ones already written, so the product may take the place of either factor.
        public void Multiply(ReadOnlySpan<ulong> left, ReadOnlySpan<ulong> right, Span<ulong> product)
        {
            int limbs = _modulus.Length;
            Column column = default;
            for (int i = 0; i < limbs; i++)
            {
                column.AddProducts(left[..(i + 1)], right[..(i + 1)]);
                column.AddProducts(_quotient[..i], _modulus[1..(i + 1)]);
                _quotient[i] = column.Lowest * _negativeInverse;
                column.AddProducts(_quotient.Slice(i, 1), _modulus[..1]);
                column.Shift();
            }

            for (int i = 1; i <= limbs; i++)
            {
                column.AddProducts(left[i..], right[i..]);
                column.AddProducts(_quotient[i..], _modulus[i..]);
                product[i - 1] = column.Lowest;
                column.Shift();
            }

            Reduce(product, column.Lowest);
        }

        // Brings number + highest * R, which is below twice the modulus, below the modulus.
        private void Reduce(Span<ulong> number, ulong highest)
        {
            ReadOnlySpan<ulong> modulus = _modulus;
            ulong borrow = 0;
            for (int i = 0; i < modulus.Length; i++)
            {
                Subtract(number[i], modulus[i], ref borrow);
            }

            // Zero when there is nothing to take off: subtracting borrows and no highest bit covers it. Else all ones.
            ulong mask = (borrow & (highest ^ 1)) - 1;
            borrow = 0;
            for (int i = 0; i < modulus.Length; i++)
            {
                number[i] = Subtract(number[i], modulus[i] & mask, ref borrow);
            }
        }

        // The borrow comes from the operands' bits, because a comparison may be compiled to a branch.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong Subtract(ulong left, ulong right, ref ulong borrow)
        {
            ulong difference = left - right - borrow;
            borrow = ((~left & right) | (~(left ^ right) & difference)) >> (LimbBits - 1);
            return difference;
        }
    }

    // A sum of 128-bit products, kept as four sums of their 32-bit pieces. Each has 32 bits to spare, enough for 2^32
    // products, so an addition leaves no carry to look for.
    private struct Column
    {
        private ulong _sum0;
        private ulong _sum1;
        private ulong _sum2;
        private ulong _sum3;

        public readonly ulong Lowest => _sum0 + (_sum1 << 32);

        // Adds left[0] * right[^1] + left[1] * right[^2] + ... + left[^1] * right[0]; the two are equally long. Nearly all of
        // the time is spent here, and a key exchange is over before the runtime would have replaced an unoptimized version.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void AddProducts(ReadOnlySpan<ulong> left, ReadOnlySpan<ulong> right)
        {
            // Locals, so that the sums stay in registers.
            ulong sum0 = _sum0;
            ulong sum1 = _sum1;
            ulong sum2 = _sum2;
            ulong sum3 = _sum3;
            for (int i = 0, j = right.Length - 1; j >= 0; i++, j--)
            {
                ulong high = Math.BigMul(left[i], right[j], out ulong low);
                sum0 += (uint)low;
                sum1 += low >> 32;
                sum2 += (uint)high;
                sum3 += high >> 32;
            }

            _sum0 = sum0;
            _sum1 = sum1;
            _sum2 = sum2;
            _sum3 = sum3;
        }

        // Drops the lowest limb, whose carry goes to the next.
        public void Shift()
        {
            _sum0 = _sum2 + ((_sum1 + (_sum0 >> 32)) >> 32);
            _sum1 = _sum3;
            _sum2 = 0;
            _sum3 = 0;
        }
    }
}
