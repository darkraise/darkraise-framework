using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace RemoteCryptoSpike.Kem;

/// <summary>
/// ML-KEM-768 (FIPS 203: k = 3, eta1 = eta2 = 2, du = 10, dv = 4) in its internal, derandomized form: the caller
/// supplies the seeds d and z and the message m. SHA-3 and SHAKE are the platform's.
/// </summary>
internal static class MlKem768
{
    public const int SeedSize = 32;
    public const int SharedSecretSize = 32;
    public const int EncapsulationKeySize = VectorBytes + 32;
    public const int DecapsulationKeySize = VectorBytes + EncapsulationKeySize + 32 + 32;
    public const int CiphertextSize = (K * UBytes) + VBytes;

    private const int K = 3;
    private const int N = Ntt.N;
    private const int PolyBytes = 384;
    private const int VectorBytes = K * PolyBytes;
    private const int UBytes = 320;
    private const int VBytes = 128;

    /// <summary>ML-KEM.KeyGen_internal: the keys of the seeds d and z.</summary>
    public static void KeyGen(ReadOnlySpan<byte> d, ReadOnlySpan<byte> z, Span<byte> ek, Span<byte> dk)
    {
        // (rho, sigma) = G(d || k)
        Span<byte> seed = stackalloc byte[SeedSize + 1];
        d.CopyTo(seed);
        seed[SeedSize] = K;
        Span<byte> expanded = stackalloc byte[64];
        SHA3_512.HashData(seed, expanded);
        ReadOnlySpan<byte> rho = expanded[..32];
        ReadOnlySpan<byte> sigma = expanded[32..];

        Span<short> a = stackalloc short[K * K * N];
        SampleMatrix(a, rho, transposed: false);

        Span<short> s = stackalloc short[K * N];
        Span<short> e = stackalloc short[K * N];
        Span<short> t = stackalloc short[K * N];
        SampleNoise(s, sigma, 0);
        SampleNoise(e, sigma, K);
        Transform(s);
        Transform(e);

        // t = A s + e, in the transform's domain. The products carry 2^-16, which ToMontgomery takes out.
        for (int i = 0; i < K; i++)
        {
            Span<short> row = Row(t, i);
            InnerProduct(row, a.Slice(K * i * N, K * N), s);
            Ntt.ToMontgomery(row);
            Add(row, Row(e, i));
            Ntt.Reduce(row);
        }

        EncodeVector(t, ek);
        rho.CopyTo(ek[VectorBytes..]);

        // dk = the decryption key, the encapsulation key, its hash and z.
        EncodeVector(s, dk);
        ek[..EncapsulationKeySize].CopyTo(dk[VectorBytes..]);
        SHA3_256.HashData(ek[..EncapsulationKeySize], dk.Slice(VectorBytes + EncapsulationKeySize, 32));
        z.CopyTo(dk[(VectorBytes + EncapsulationKeySize + 32)..]);
    }

    /// <summary>ML-KEM.Encaps_internal: the ciphertext and shared secret of the message m.</summary>
    public static void Encaps(ReadOnlySpan<byte> ek, ReadOnlySpan<byte> m, Span<byte> c, Span<byte> k)
    {
        // (K, r) = G(m || H(ek))
        Span<byte> input = stackalloc byte[64];
        m.CopyTo(input);
        SHA3_256.HashData(ek, input[32..]);
        Span<byte> secretAndCoins = stackalloc byte[64];
        SHA3_512.HashData(input, secretAndCoins);

        Encrypt(ek, m, secretAndCoins[32..], c);
        secretAndCoins[..SharedSecretSize].CopyTo(k);
    }

    /// <summary>
    /// ML-KEM.Decaps_internal: the shared secret of a ciphertext, or, when encrypting the decrypted message again
    /// does not give that ciphertext, the implicit-rejection value J(z || c).
    /// </summary>
    public static void Decaps(ReadOnlySpan<byte> dk, ReadOnlySpan<byte> c, Span<byte> k)
    {
        ReadOnlySpan<byte> ek = dk.Slice(VectorBytes, EncapsulationKeySize);
        ReadOnlySpan<byte> h = dk.Slice(VectorBytes + EncapsulationKeySize, 32);
        ReadOnlySpan<byte> z = dk.Slice(VectorBytes + EncapsulationKeySize + 32, 32);

        // (K', r') = G(m' || h)
        Span<byte> input = stackalloc byte[64];
        Decrypt(dk[..VectorBytes], c, input[..32]);
        h.CopyTo(input[32..]);
        Span<byte> secretAndCoins = stackalloc byte[64];
        SHA3_512.HashData(input, secretAndCoins);

        Span<byte> rejectionInput = stackalloc byte[32 + CiphertextSize];
        z.CopyTo(rejectionInput);
        c.CopyTo(rejectionInput[32..]);
        Span<byte> rejection = stackalloc byte[SharedSecretSize];
        Shake256.HashData(rejectionInput, rejection);

        Span<byte> again = stackalloc byte[CiphertextSize];
        Encrypt(ek, input[..32], secretAndCoins[32..], again);
        bool same = CryptographicOperations.FixedTimeEquals(c, again);
        SelectSecret(k, secretAndCoins[..SharedSecretSize], rejection, same);
    }

    /// <summary>
    /// Writes <paramref name="secret"/> when <paramref name="same"/> and <paramref name="rejection"/> otherwise,
    /// through a mask made from the flag's byte.
    /// </summary>
    public static void SelectSecret(Span<byte> k, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> rejection, bool same)
    {
        int mask = -Unsafe.BitCast<bool, byte>(same);
        for (int i = 0; i < SharedSecretSize; i++)
        {
            k[i] = (byte)((secret[i] & mask) | (rejection[i] & ~mask));
        }
    }

    /// <summary>FIPS 203 section 7.2: the key has the right length and every coefficient in it is below q.</summary>
    public static bool CheckEncapsulationKey(ReadOnlySpan<byte> ek)
    {
        if (ek.Length != EncapsulationKeySize)
        {
            return false;
        }

        Span<short> coefficients = stackalloc short[N];
        for (int i = 0; i < K; i++)
        {
            Poly.Decode(coefficients, 12, ek.Slice(PolyBytes * i, PolyBytes));
            foreach (short coefficient in coefficients)
            {
                if (coefficient >= Ntt.Q)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>FIPS 203 section 7.3: the key has the right length and holds the hash of its encapsulation key.</summary>
    public static bool CheckDecapsulationKey(ReadOnlySpan<byte> dk)
    {
        if (dk.Length != DecapsulationKeySize)
        {
            return false;
        }

        Span<byte> hash = stackalloc byte[32];
        SHA3_256.HashData(dk.Slice(VectorBytes, EncapsulationKeySize), hash);
        return CryptographicOperations.FixedTimeEquals(hash, dk.Slice(VectorBytes + EncapsulationKeySize, 32));
    }

    // K-PKE.Encrypt
    private static void Encrypt(ReadOnlySpan<byte> ek, ReadOnlySpan<byte> m, ReadOnlySpan<byte> coins, Span<byte> c)
    {
        Span<short> t = stackalloc short[K * N];
        for (int i = 0; i < K; i++)
        {
            Poly.Decode(Row(t, i), 12, ek.Slice(PolyBytes * i, PolyBytes));
        }

        Span<short> a = stackalloc short[K * K * N];
        SampleMatrix(a, ek.Slice(VectorBytes, 32), transposed: true);

        Span<short> y = stackalloc short[K * N];
        Span<short> e1 = stackalloc short[K * N];
        Span<short> e2 = stackalloc short[N];
        Span<short> u = stackalloc short[K * N];
        Span<short> v = stackalloc short[N];
        Span<short> mu = stackalloc short[N];
        SampleNoise(y, coins, 0);
        SampleNoise(e1, coins, K);
        SampleNoise(e2, coins, 2 * K);
        Transform(y);

        // u = A^T y + e1 and v = t^T y + e2 + mu. The inverse transform puts back the 2^16 the products lost.
        for (int i = 0; i < K; i++)
        {
            Span<short> row = Row(u, i);
            InnerProduct(row, a.Slice(K * i * N, K * N), y);
            Ntt.Inverse(row);
            Add(row, Row(e1, i));
            Ntt.Reduce(row);
            Poly.Compress(row, 10);
            Poly.Encode(row, 10, c.Slice(UBytes * i, UBytes));
        }

        Poly.FromMessage(mu, m);
        InnerProduct(v, t, y);
        Ntt.Inverse(v);
        Add(v, e2);
        Add(v, mu);
        Ntt.Reduce(v);
        Poly.Compress(v, 4);
        Poly.Encode(v, 4, c.Slice(K * UBytes, VBytes));
    }

    // K-PKE.Decrypt
    private static void Decrypt(ReadOnlySpan<byte> dkPke, ReadOnlySpan<byte> c, Span<byte> m)
    {
        Span<short> u = stackalloc short[K * N];
        Span<short> s = stackalloc short[K * N];
        Span<short> v = stackalloc short[N];
        Span<short> w = stackalloc short[N];
        for (int i = 0; i < K; i++)
        {
            Span<short> row = Row(u, i);
            Poly.Decode(row, 10, c.Slice(UBytes * i, UBytes));
            Poly.Decompress(row, 10);
            Poly.Decode(Row(s, i), 12, dkPke.Slice(PolyBytes * i, PolyBytes));
        }

        Transform(u);
        Poly.Decode(v, 4, c.Slice(K * UBytes, VBytes));
        Poly.Decompress(v, 4);

        // w = v - s^T u
        InnerProduct(w, s, u);
        Ntt.Inverse(w);
        for (int j = 0; j < N; j++)
        {
            w[j] = (short)(v[j] - w[j]);
        }

        Ntt.Reduce(w);
        Poly.ToMessage(w, m);
    }

    // The matrix A from the public seed, row by row; transposed, entry (i, j) holds A's (j, i).
    private static void SampleMatrix(Span<short> a, ReadOnlySpan<byte> rho, bool transposed)
    {
        for (int i = 0; i < K; i++)
        {
            for (int j = 0; j < K; j++)
            {
                Span<short> entry = a.Slice(((K * i) + j) * N, N);
                if (transposed)
                {
                    Poly.SampleNtt(entry, rho, (byte)i, (byte)j);
                }
                else
                {
                    Poly.SampleNtt(entry, rho, (byte)j, (byte)i);
                }
            }
        }
    }

    // One noise polynomial per 256 coefficients of r, from PRF(seed, nonce), the nonce counting up.
    private static void SampleNoise(Span<short> r, ReadOnlySpan<byte> seed, int nonce)
    {
        Span<byte> input = stackalloc byte[SeedSize + 1];
        Span<byte> bytes = stackalloc byte[N / 2];
        seed.CopyTo(input);
        for (int at = 0; at < r.Length; at += N)
        {
            input[SeedSize] = (byte)nonce++;
            Shake256.HashData(input, bytes);
            Poly.SampleCbd(r.Slice(at, N), bytes);
        }
    }

    private static void Transform(Span<short> vector)
    {
        for (int at = 0; at < vector.Length; at += N)
        {
            Ntt.Forward(vector.Slice(at, N));
            Ntt.Reduce(vector.Slice(at, N));
        }
    }

    // r = the sum of the K products a[j] * b[j], each coefficient times 2^-16 and reduced.
    private static void InnerProduct(Span<short> r, ReadOnlySpan<short> a, ReadOnlySpan<short> b)
    {
        r.Clear();
        for (int j = 0; j < K; j++)
        {
            Ntt.BaseMul(r, a.Slice(j * N, N), b.Slice(j * N, N));
        }

        Ntt.Reduce(r);
    }

    private static void Add(Span<short> r, ReadOnlySpan<short> a)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = (short)(r[j] + a[j]);
        }
    }

    private static void EncodeVector(Span<short> vector, Span<byte> bytes)
    {
        for (int i = 0; i < K; i++)
        {
            Poly.ToPositive(Row(vector, i));
            Poly.Encode(Row(vector, i), 12, bytes.Slice(PolyBytes * i, PolyBytes));
        }
    }

    private static Span<short> Row(Span<short> vector, int i) => vector.Slice(i * N, N);
}
