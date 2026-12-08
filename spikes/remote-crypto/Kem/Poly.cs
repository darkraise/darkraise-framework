using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RemoteCryptoSpike.Kem;

/// <summary>
/// Operations on one polynomial of 256 coefficients modulo q: compression, message coding, sampling and byte
/// encoding (FIPS 203 sections 4.2.1 and 4.2.2). No coefficient is divided or used as an index.
/// </summary>
internal static class Poly
{
    private const int N = Ntt.N;
    private const int Q = Ntt.Q;

    /// <summary>
    /// Replaces every coefficient x, between -q and q, by round(2^d / q * x) mod 2^d, for d = 10 or 4. The division
    /// by q is a multiplication by 2^32 / q or 2^28 / q and a shift, exact over the whole range of x.
    /// </summary>
    public static void Compress(Span<short> r, int d)
    {
        for (int j = 0; j < N; j++)
        {
            uint x = (uint)(r[j] + ((r[j] >> 15) & Q));
            r[j] =
                d == 10
                    ? (short)((((ulong)((x << 10) + 1665) * 1290167) >> 32) & 0x3ff)
                    : (short)((((x << 4) + 1665) * 80635 >> 28) & 0xf);
        }
    }

    /// <summary>Replaces every coefficient y, below 2^d, by round(q / 2^d * y).</summary>
    public static void Decompress(Span<short> r, int d)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = (short)(((r[j] * Q) + (1 << (d - 1))) >> d);
        }
    }

    /// <summary>Sets each coefficient to 0 or (q + 1) / 2 from one bit of the 32-byte message, through a mask.</summary>
    public static void FromMessage(Span<short> r, ReadOnlySpan<byte> message)
    {
        for (int j = 0; j < N; j++)
        {
            int mask = -((message[j >> 3] >> (j & 7)) & 1);
            r[j] = (short)(mask & ((Q + 1) / 2));
        }
    }

    /// <summary>Writes one bit per coefficient x, between -q and q: 1 when x is nearer q / 2 than 0.</summary>
    public static void ToMessage(ReadOnlySpan<short> r, Span<byte> message)
    {
        message[..(N / 8)].Clear();
        for (int j = 0; j < N; j++)
        {
            uint x = (uint)(r[j] + ((r[j] >> 15) & Q));
            uint bit = (((x << 1) + 1665) * 80635 >> 28) & 1;
            message[j >> 3] |= (byte)(bit << (j & 7));
        }
    }

    /// <summary>
    /// The centred binomial distribution with eta = 2 over 128 bytes: each coefficient is the sum of two bits less
    /// the sum of two more.
    /// </summary>
    public static void SampleCbd(Span<short> r, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < N / 8; i++)
        {
            uint t = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(4 * i)..]);
            uint d = (t & 0x55555555) + ((t >> 1) & 0x55555555);
            for (int j = 0; j < 8; j++)
            {
                int a = (int)(d >> (4 * j)) & 3;
                int b = (int)(d >> ((4 * j) + 2)) & 3;
                r[(8 * i) + j] = (short)(a - b);
            }
        }
    }

    /// <summary>
    /// A uniform polynomial in the transform's domain from the public seed and two indices, by rejection: the
    /// number of bytes read depends on the seed, which is public.
    /// </summary>
    public static void SampleNtt(Span<short> r, ReadOnlySpan<byte> seed, byte first, byte second)
    {
        Span<byte> input = stackalloc byte[34];
        seed.CopyTo(input);
        input[32] = first;
        input[33] = second;

        // One call per attempt, because not every platform's SHAKE can be read in pieces (OpenSSL before 3.3
        // cannot). A longer output begins with the shorter one, so a further attempt reads the same stream on.
        // Four blocks hold 448 candidates, of which 364 are accepted on average.
        Span<byte> stream = stackalloc byte[4 * 168];
        while (true)
        {
            Shake128.HashData(input, stream);
            int count = 0;
            for (int at = 0; at < stream.Length && count < N; at += 3)
            {
                int low = stream[at] | ((stream[at + 1] & 0x0f) << 8);
                int high = (stream[at + 1] >> 4) | (stream[at + 2] << 4);
                if (low < Q)
                {
                    r[count++] = (short)low;
                }

                if (high < Q && count < N)
                {
                    r[count++] = (short)high;
                }
            }

            if (count == N)
            {
                return;
            }

            stream = new byte[2 * stream.Length];
        }
    }

    /// <summary>Makes every coefficient, between -q and q, its representative from 0 to q - 1.</summary>
    public static void ToPositive(Span<short> r)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = (short)(r[j] + ((r[j] >> 15) & Q));
        }
    }

    /// <summary>Packs the low <paramref name="bits"/> bits of each coefficient, 12, 10 or 4, low bits first.</summary>
    public static void Encode(ReadOnlySpan<short> r, int bits, Span<byte> bytes)
    {
        uint pending = 0;
        int pendingBits = 0;
        int at = 0;
        for (int j = 0; j < N; j++)
        {
            pending |= ((uint)r[j] & ((1u << bits) - 1)) << pendingBits;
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
        for (int j = 0; j < N; j++)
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
}
