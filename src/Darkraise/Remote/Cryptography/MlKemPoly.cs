using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Cryptography;

// The operations of FIPS 203 4.2 on one polynomial of 256 coefficients modulo q: compression, byte encoding, sampling and
// the coding of a message. All but SampleNtt work on secrets: they branch on, index by and shift by public numbers only, and
// divide nothing.
internal static class MlKemPoly
{
    private const int N = MlKemNtt.N;
    private const int Q = MlKemNtt.Q;

    // Replaces every coefficient x, between -q and q, by round(2^d / q * x) modulo 2^d. The division by q is a multiplication
    // by its reciprocal, which the compiler computes, and is exact for every x and every d up to 11.
    public static void Compress(Span<short> r, int d)
    {
        for (int j = 0; j < r.Length; j++)
        {
            r[j] = (short)Compress(r[j], d);
        }
    }

    // Replaces every coefficient y, below 2^d, by round(q / 2^d * y).
    public static void Decompress(Span<short> r, int d)
    {
        for (int j = 0; j < r.Length; j++)
        {
            r[j] = (short)(((r[j] * Q) + (1 << (d - 1))) >> d);
        }
    }

    // Adds round(q / 2) to the coefficient of every one bit of the 32-byte message, through a mask.
    public static void AddMessage(Span<short> r, ReadOnlySpan<byte> message)
    {
        for (int j = 0; j < N; j++)
        {
            int mask = -((message[j / 8] >> (j % 8)) & 1);
            r[j] = (short)(r[j] + (mask & ((Q + 1) / 2)));
        }
    }

    // The 32-byte message of a polynomial: a one bit for each coefficient, between -q and q, that is nearer q / 2 than 0.
    public static void ToMessage(ReadOnlySpan<short> r, Span<byte> message)
    {
        for (int i = 0; i < N / 8; i++)
        {
            uint bits = 0;
            for (int j = 0; j < 8; j++)
            {
                bits |= Compress(r[(8 * i) + j], 1) << j;
            }

            message[i] = (byte)bits;
        }
    }

    // The centred binomial distribution with eta = 2 over 128 random bytes: a coefficient is the sum of two bits less the sum
    // of the next two.
    public static void SampleCbd(Span<short> r, ReadOnlySpan<byte> random)
    {
        for (int i = 0; i < N / 8; i++)
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(random[(4 * i)..]);
            uint sums = (bits & 0x55555555) + ((bits >> 1) & 0x55555555);
            for (int j = 0; j < 8; j++)
            {
                int sum = (int)(sums >> (4 * j));
                r[(8 * i) + j] = (short)((sum & 3) - ((sum >> 2) & 3));
            }
        }
    }

    // A uniform polynomial in the transform's domain from the public seed and two indices: 12 bits of SHAKE128 at a time,
    // left out when they are not below q. How much of the stream that takes depends on the seed, which is public.
    public static void SampleNtt(Span<short> r, ReadOnlySpan<byte> seed, int first, int second)
    {
        Span<byte> input = stackalloc byte[MlKem768.SeedSize + 2];
        seed.CopyTo(input);
        input[MlKem768.SeedSize] = (byte)first;
        input[MlKem768.SeedSize + 1] = (byte)second;

        Keccak.Reader stream = Keccak.Shake128(input);
        Span<byte> block = stackalloc byte[Keccak.Shake128Rate];
        int count = 0;
        while (count < N)
        {
            stream.Read(block);
            for (int at = 0; at < block.Length && count < N; at += 3)
            {
                int low = block[at] | ((block[at + 1] & 0x0F) << 8);
                int high = (block[at + 1] >> 4) | (block[at + 2] << 4);
                if (low < Q)
                {
                    r[count++] = (short)low;
                }

                if (high < Q && count < N)
                {
                    r[count++] = (short)high;
                }
            }
        }
    }

    // Packs each coefficient, which has to fit, into 12, 10 or 4 bits, low bit first. A negative coefficient is encoded as the
    // one q above it.
    public static void Encode(ReadOnlySpan<short> r, int bits, Span<byte> bytes)
    {
        uint pending = 0;
        int pendingBits = 0;
        int at = 0;
        for (int j = 0; j < r.Length; j++)
        {
            pending |= ToPositive(r[j]) << pendingBits;
            pendingBits += bits;
            while (pendingBits >= 8)
            {
                bytes[at++] = (byte)pending;
                pending >>= 8;
                pendingBits -= 8;
            }
        }
    }

    public static void Decode(Span<short> r, int bits, ReadOnlySpan<byte> bytes)
    {
        uint pending = 0;
        int pendingBits = 0;
        int at = 0;
        for (int j = 0; j < r.Length; j++)
        {
            while (pendingBits < bits)
            {
                pending |= (uint)bytes[at++] << pendingBits;
                pendingBits += 8;
            }

            r[j] = (short)(pending & ((1u << bits) - 1));
            pending >>= bits;
            pendingBits -= bits;
        }
    }

    // Division by q = multiplication by 2^36 / q, rounded up: exact below 2^24, where the error stays under 1 / q.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Compress(short x, int d)
    {
        const ulong Reciprocal = ((1UL << 36) + Q - 1) / Q;
        ulong scaled = ((ulong)ToPositive(x) << d) + (Q / 2);
        return (uint)((scaled * Reciprocal) >> 36) & ((1u << d) - 1);
    }

    // The representative from 0 to q - 1 of a coefficient between -q and q.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ToPositive(short x) => (uint)(x + ((x >> 15) & Q));
}
