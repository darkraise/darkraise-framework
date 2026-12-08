namespace RemoteCryptoSpike.Kem;

/// <summary>
/// Arithmetic modulo q = 3329 on 16-bit coefficients and the number-theoretic transform of FIPS 203, with the
/// roots of unity kept in Montgomery form (times 2^16).
/// </summary>
internal static class Ntt
{
    public const int N = 256;
    public const int Q = 3329;

    // q^-1 mod 2^16, as a signed 16-bit value.
    private const short QInverse = -3327;

    // 2^32 mod q: multiplying by it through MontgomeryReduce multiplies by 2^16.
    private const short MontgomerySquared = 1353;

    // 2^32 / 128 mod q: the inverse transform's scaling, with one factor of 2^16 left in.
    private const short InverseScale = 1441;

    // Zetas[i] = 17^BitReverse7(i) * 2^16 mod q, between -q/2 and q/2.
    private static readonly short[] Zetas = BuildZetas();

    /// <summary>Returns a * 2^-16 mod q, strictly between -q and q, for |a| below 2^15 * q.</summary>
    public static short MontgomeryReduce(int a)
    {
        short t = (short)((short)a * QInverse);
        return (short)((a - (t * Q)) >> 16);
    }

    /// <summary>Returns a mod q, between -(q - 1) / 2 and (q - 1) / 2.</summary>
    public static short BarrettReduce(short a)
    {
        const int Multiplier = ((1 << 26) + (Q / 2)) / Q;
        int t = ((Multiplier * a) + (1 << 25)) >> 26;
        return (short)(a - (t * Q));
    }

    /// <summary>The transform in place. Coefficients grow by at most 7q; nothing is reduced.</summary>
    public static void Forward(Span<short> r)
    {
        int k = 1;
        for (int length = 128; length >= 2; length >>= 1)
        {
            for (int start = 0; start < N; start += 2 * length)
            {
                short zeta = Zetas[k++];
                for (int j = start; j < start + length; j++)
                {
                    short t = MontgomeryReduce(zeta * r[j + length]);
                    r[j + length] = (short)(r[j] - t);
                    r[j] = (short)(r[j] + t);
                }
            }
        }
    }

    /// <summary>The inverse transform in place, with the result multiplied by 2^16.</summary>
    public static void Inverse(Span<short> r)
    {
        int k = 127;
        for (int length = 2; length <= 128; length <<= 1)
        {
            for (int start = 0; start < N; start += 2 * length)
            {
                short zeta = Zetas[k--];
                for (int j = start; j < start + length; j++)
                {
                    short t = r[j];
                    r[j] = BarrettReduce((short)(t + r[j + length]));
                    r[j + length] = MontgomeryReduce(zeta * (short)(r[j + length] - t));
                }
            }
        }

        for (int j = 0; j < N; j++)
        {
            r[j] = MontgomeryReduce(r[j] * InverseScale);
        }
    }

    /// <summary>
    /// Adds to <paramref name="r"/> the product of two transformed polynomials, each coefficient times 2^-16:
    /// 128 products of degree-one polynomials modulo X^2 - zeta.
    /// </summary>
    public static void BaseMul(Span<short> r, ReadOnlySpan<short> a, ReadOnlySpan<short> b)
    {
        for (int i = 0; i < N / 4; i++)
        {
            short zeta = Zetas[64 + i];
            int at = 4 * i;
            BaseMul(r.Slice(at, 2), a.Slice(at, 2), b.Slice(at, 2), zeta);
            BaseMul(r.Slice(at + 2, 2), a.Slice(at + 2, 2), b.Slice(at + 2, 2), (short)-zeta);
        }
    }

    /// <summary>Multiplies every coefficient by 2^16.</summary>
    public static void ToMontgomery(Span<short> r)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = MontgomeryReduce(r[j] * MontgomerySquared);
        }
    }

    public static void Reduce(Span<short> r)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = BarrettReduce(r[j]);
        }
    }

    private static void BaseMul(Span<short> r, ReadOnlySpan<short> a, ReadOnlySpan<short> b, short zeta)
    {
        int high = MontgomeryReduce(MontgomeryReduce(a[1] * b[1]) * zeta) + MontgomeryReduce(a[0] * b[0]);
        int low = MontgomeryReduce(a[0] * b[1]) + MontgomeryReduce(a[1] * b[0]);
        r[0] = (short)(r[0] + high);
        r[1] = (short)(r[1] + low);
    }

    private static short[] BuildZetas()
    {
        // Powers of the 256th root of unity 17, in the order the transform's layers use them.
        short[] zetas = new short[128];
        for (int i = 0; i < zetas.Length; i++)
        {
            int exponent = 0;
            for (int bit = 0; bit < 7; bit++)
            {
                exponent |= ((i >> bit) & 1) << (6 - bit);
            }

            int power = 1;
            for (int step = 0; step < exponent; step++)
            {
                power = power * 17 % Q;
            }

            int montgomery = (power << 16) % Q;
            zetas[i] = (short)(montgomery > Q / 2 ? montgomery - Q : montgomery);
        }

        return zetas;
    }
}
