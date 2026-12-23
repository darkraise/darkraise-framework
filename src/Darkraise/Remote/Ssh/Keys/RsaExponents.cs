using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

// The exponents d mod (p - 1) and d mod (q - 1) of an RSA key. The platform asks for them, and the key files of OpenSSH and of
// PuTTY do not hold them, since they follow from the rest.
// BigInteger would divide in one line, but nobody can clear its arrays. This is long division in base two on spans that are
// cleared: about a millisecond for a key of 4,096 bits, which is loaded once. Its time depends on the lengths alone.
[Experimental("DRREMOTE001")]
internal static class RsaExponents
{
    // Half of the longest modulus, 16,384 bits.
    private const int MaxPrimeSize = 1024;

    // Big-endian numbers, with or without leading zeros. Each result fills its span, with zeros in front, and the span is at
    // least as long as its prime. p and q are odd and above 1, as primes of an RSA key are; whether they are primes is not
    // looked at.
    public static void Derive(ReadOnlySpan<byte> d, ReadOnlySpan<byte> p, ReadOnlySpan<byte> q, Span<byte> dp, Span<byte> dq)
    {
        Reduce(d, Prime(p, dp.Length, nameof(p)), 1, dp);
        Reduce(d, Prime(q, dq.Length, nameof(q)), 1, dq);
    }

    // Whether the numbers of a key belong together: the public exponent undoes both private ones, and inverseQ undoes q modulo
    // p. A signature does not show that on every system: Windows takes no more than the public half and the primes, and works
    // out the rest by itself. The primes are those that Derive has taken.
    public static bool Match(
        ReadOnlySpan<byte> exponent,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q,
        ReadOnlySpan<byte> dp,
        ReadOnlySpan<byte> dq,
        ReadOnlySpan<byte> inverseQ
    ) => LeavesOne(exponent, dp, p, 1) && LeavesOne(exponent, dq, q, 1) && LeavesOne(q, inverseQ, p, 0);

    // Whether 1 is left of a times b when it is divided by the prime less `less`.
    private static bool LeavesOne(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> prime, uint less)
    {
        using var product = new SecretBuffer(a.Length + b.Length);
        Span<byte> digits = product.Span;
        for (int i = a.Length - 1; i >= 0; i--)
        {
            uint carry = 0;
            for (int j = b.Length - 1; j >= 0; j--)
            {
                carry += ((uint)a[i] * b[j]) + digits[i + j + 1];
                digits[i + j + 1] = (byte)carry;
                carry >>= 8;
            }

            digits[i] = (byte)carry;
        }

        using var rest = new SecretBuffer(prime.Length);
        Reduce(digits, prime.TrimStart((byte)0), less, rest.Span);
        return rest.Span[^1] == 1 && !rest.Span[..^1].ContainsAnyExcept((byte)0);
    }

    private static ReadOnlySpan<byte> Prime(ReadOnlySpan<byte> value, int resultSize, string name)
    {
        value = value.TrimStart((byte)0);
        if (value.IsEmpty || (value[^1] & 1) == 0 || value is [1])
        {
            throw new ArgumentException("A prime of an RSA key is odd and above 1.", name);
        }

        if (value.Length > Math.Min(MaxPrimeSize, resultSize))
        {
            throw new ArgumentException("The prime is longer than its exponent's span, or than half of any RSA key.", name);
        }

        return value;
    }

    // The value modulo the prime less `less`, which is 0 or 1.
    private static void Reduce(ReadOnlySpan<byte> value, ReadOnlySpan<byte> prime, uint less, Span<byte> result)
    {
        int limbs = (prime.Length + sizeof(uint) - 1) / sizeof(uint);
        Span<uint> modulus = stackalloc uint[limbs];
        Span<uint> remainder = stackalloc uint[limbs];
        Span<uint> difference = stackalloc uint[limbs];
        try
        {
            modulus.Clear();
            for (int i = 0; i < prime.Length; i++)
            {
                modulus[i / sizeof(uint)] |= (uint)prime[prime.Length - 1 - i] << (8 * (i % sizeof(uint)));
            }

            // The prime is odd, so nothing is borrowed.
            modulus[0] -= less;
            remainder.Clear();
            for (int i = 0; i < value.Length; i++)
            {
                for (int bit = 7; bit >= 0; bit--)
                {
                    TakeIn((uint)(value[i] >> bit) & 1, modulus, remainder, difference);
                }
            }

            for (int i = 0; i < result.Length; i++)
            {
                uint limb = i / sizeof(uint) < limbs ? remainder[i / sizeof(uint)] : 0;
                result[result.Length - 1 - i] = (byte)(limb >> (8 * (i % sizeof(uint))));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(modulus));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(remainder));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(difference));
        }
    }

    // One step: the remainder becomes twice itself plus the next bit of the number, less the modulus when that is not smaller.
    // It was below the modulus, so once is enough.
    private static void TakeIn(uint bit, ReadOnlySpan<uint> modulus, Span<uint> remainder, Span<uint> difference)
    {
        uint carry = bit;
        uint borrow = 0;
        for (int i = 0; i < remainder.Length; i++)
        {
            uint limb = (remainder[i] << 1) | carry;
            carry = remainder[i] >> 31;
            remainder[i] = limb;
            ulong lower = (ulong)limb - modulus[i] - borrow;
            difference[i] = (uint)lower;
            borrow = (uint)(lower >> 63);
        }

        // The doubled number is not smaller when it has a bit above the limbs or when nothing had to be borrowed.
        uint taken = 0 - (carry | (1 - borrow));
        for (int i = 0; i < remainder.Length; i++)
        {
            remainder[i] = (difference[i] & taken) | (remainder[i] & ~taken);
        }
    }
}
