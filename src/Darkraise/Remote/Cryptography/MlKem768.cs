using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// ML-KEM-768 (FIPS 203 with k = 3, eta1 = eta2 = 2, du = 10 and dv = 4) in the internal form of its section 6, where the
// caller supplies the randomness: the seeds d and z of a key, and the message m of an encapsulation. It is constant-time in
// every secret, allocates nothing and clears the secrets it held. An exchange goes through MlKem768KeyPair, which prefers the
// platform's implementation.
internal static class MlKem768
{
    public const int SeedSize = 32;
    public const int SharedSecretSize = 32;
    public const int EncapsulationKeySize = VectorSize + SeedSize;
    public const int DecapsulationKeySize = VectorSize + EncapsulationKeySize + HashSize + SeedSize;
    public const int CiphertextSize = (K * CompressedUSize) + CompressedVSize;

    private const int K = 3;
    private const int N = MlKemNtt.N;
    private const int HashSize = Keccak.Sha3_256Size;

    // The bits of a coefficient in a key, in the ciphertext's u and in its v, and the bytes of a polynomial of each.
    private const int KeyBits = 12;
    private const int UBits = 10;
    private const int VBits = 4;
    private const int PolynomialSize = N * KeyBits / 8;
    private const int CompressedUSize = N * UBits / 8;
    private const int CompressedVSize = N * VBits / 8;
    private const int VectorSize = K * PolynomialSize;

    // ML-KEM.KeyGen_internal.
    public static void KeyGen(
        ReadOnlySpan<byte> d,
        ReadOnlySpan<byte> z,
        Span<byte> encapsulationKey,
        Span<byte> decapsulationKey
    )
    {
        RequireLength(d, SeedSize);
        RequireLength(z, SeedSize);
        RequireLength(encapsulationKey, EncapsulationKeySize);
        RequireLength(decapsulationKey, DecapsulationKeySize);

        // G(d || k) is rho, the public seed of the matrix A, and sigma, the secret seed of the noise.
        Span<byte> input = stackalloc byte[SeedSize + 1];
        Span<byte> seeds = stackalloc byte[2 * SeedSize];
        d.CopyTo(input);
        input[SeedSize] = K;
        Keccak.Sha3_512(input, seeds);
        ReadOnlySpan<byte> rho = seeds[..SeedSize];

        // The noise is s, then e.
        Span<short> noise = stackalloc short[2 * K * N];
        SampleNoise(noise, seeds[SeedSize..]);
        Transform(noise);

        // t = A s + e, in the transform's domain. The entry of A in row i and column j is sampled from rho || j || i.
        Span<int> sums = stackalloc int[N];
        Span<short> entry = stackalloc short[N];
        Span<short> t = stackalloc short[N];
        for (int i = 0; i < K; i++)
        {
            sums.Clear();
            for (int j = 0; j < K; j++)
            {
                MlKemPoly.SampleNtt(entry, rho, j, i);
                MlKemNtt.MultiplyAdd(sums, entry, Polynomial(noise, j));
            }

            MlKemNtt.ReduceSums(t, sums);
            MlKemNtt.ToMontgomery(t);
            Add(t, Polynomial(noise, K + i));
            MlKemNtt.Reduce(t);
            MlKemPoly.Encode(t, KeyBits, encapsulationKey.Slice(i * PolynomialSize, PolynomialSize));
            MlKemPoly.Encode(Polynomial(noise, i), KeyBits, decapsulationKey.Slice(i * PolynomialSize, PolynomialSize));
        }

        rho.CopyTo(encapsulationKey[VectorSize..]);

        // After s the decapsulation key holds the encapsulation key, its hash and z.
        Span<byte> rest = decapsulationKey[VectorSize..];
        encapsulationKey.CopyTo(rest);
        Keccak.Sha3_256(encapsulationKey, rest.Slice(EncapsulationKeySize, HashSize));
        z.CopyTo(rest[(EncapsulationKeySize + HashSize)..]);

        CryptographicOperations.ZeroMemory(input);
        CryptographicOperations.ZeroMemory(seeds);
        Clear(noise);
        Clear(sums);
    }

    // ML-KEM.Encaps_internal, for a key that IsValidEncapsulationKey accepts.
    public static void Encaps(
        ReadOnlySpan<byte> encapsulationKey,
        ReadOnlySpan<byte> m,
        Span<byte> ciphertext,
        Span<byte> sharedSecret
    )
    {
        RequireLength(encapsulationKey, EncapsulationKeySize);
        RequireLength(m, SeedSize);
        RequireLength(ciphertext, CiphertextSize);
        RequireLength(sharedSecret, SharedSecretSize);

        // G(m || H(ek)) is the shared secret and the randomness of the encryption.
        Span<byte> input = stackalloc byte[SeedSize + HashSize];
        Span<byte> output = stackalloc byte[SharedSecretSize + SeedSize];
        m.CopyTo(input);
        Keccak.Sha3_256(encapsulationKey, input[SeedSize..]);
        Keccak.Sha3_512(input, output);
        Encrypt(encapsulationKey, input[..SeedSize], output[SharedSecretSize..], ciphertext);
        output[..SharedSecretSize].CopyTo(sharedSecret);

        CryptographicOperations.ZeroMemory(input);
        CryptographicOperations.ZeroMemory(output);
    }

    // ML-KEM.Decaps_internal. A ciphertext that is not what encrypting its message gives, because it was altered or made up,
    // gets the implicit rejection J(z || c), a secret nobody else has. Nothing tells the caller which one it got: a peer that
    // found out would learn the key from it, one ciphertext at a time.
    public static void Decaps(ReadOnlySpan<byte> decapsulationKey, ReadOnlySpan<byte> ciphertext, Span<byte> sharedSecret)
    {
        RequireLength(decapsulationKey, DecapsulationKeySize);
        RequireLength(ciphertext, CiphertextSize);
        RequireLength(sharedSecret, SharedSecretSize);

        ReadOnlySpan<byte> encapsulationKey = decapsulationKey.Slice(VectorSize, EncapsulationKeySize);
        ReadOnlySpan<byte> hash = decapsulationKey.Slice(VectorSize + EncapsulationKeySize, HashSize);
        ReadOnlySpan<byte> z = decapsulationKey[(VectorSize + EncapsulationKeySize + HashSize)..];

        Span<byte> input = stackalloc byte[SeedSize + HashSize];
        Span<byte> output = stackalloc byte[SharedSecretSize + SeedSize];
        Decrypt(decapsulationKey[..VectorSize], ciphertext, input[..SeedSize]);
        hash.CopyTo(input[SeedSize..]);
        Keccak.Sha3_512(input, output);

        Span<byte> rejectionInput = stackalloc byte[SeedSize + CiphertextSize];
        Span<byte> rejection = stackalloc byte[SharedSecretSize];
        z.CopyTo(rejectionInput);
        ciphertext.CopyTo(rejectionInput[SeedSize..]);
        Keccak.Shake256(rejectionInput, rejection);

        Span<byte> again = stackalloc byte[CiphertextSize];
        Encrypt(encapsulationKey, input[..SeedSize], output[SharedSecretSize..], again);
        bool isSame = CryptographicOperations.FixedTimeEquals(ciphertext, again);
        Select(sharedSecret, output[..SharedSecretSize], rejection, isSame);

        CryptographicOperations.ZeroMemory(input);
        CryptographicOperations.ZeroMemory(output);
        CryptographicOperations.ZeroMemory(rejectionInput);
        CryptographicOperations.ZeroMemory(rejection);
        CryptographicOperations.ZeroMemory(again);
    }

    // The checks of FIPS 203 7.2 on a key from a peer: its length, and every coefficient below q. The key is public.
    public static bool IsValidEncapsulationKey(ReadOnlySpan<byte> encapsulationKey)
    {
        if (encapsulationKey.Length != EncapsulationKeySize)
        {
            return false;
        }

        Span<short> coefficients = stackalloc short[K * N];
        MlKemPoly.Decode(coefficients, KeyBits, encapsulationKey[..VectorSize]);
        return !coefficients.ContainsAnyExceptInRange((short)0, (short)(MlKemNtt.Q - 1));
    }

    // The checks of FIPS 203 7.3 on a key that was not made here: its length, and the hash it holds of its public half. Nothing
    // in the module imports a key: the published vectors check this.
    public static bool IsValidDecapsulationKey(ReadOnlySpan<byte> decapsulationKey)
    {
        if (decapsulationKey.Length != DecapsulationKeySize)
        {
            return false;
        }

        Span<byte> hash = stackalloc byte[HashSize];
        Keccak.Sha3_256(decapsulationKey.Slice(VectorSize, EncapsulationKeySize), hash);
        return hash.SequenceEqual(decapsulationKey.Slice(VectorSize + EncapsulationKeySize, HashSize));
    }

    // K-PKE.Encrypt of the message m with the randomness r.
    private static void Encrypt(
        ReadOnlySpan<byte> encapsulationKey,
        ReadOnlySpan<byte> m,
        ReadOnlySpan<byte> r,
        Span<byte> ciphertext
    )
    {
        // The noise is y, then e1, then e2.
        Span<short> noise = stackalloc short[((2 * K) + 1) * N];
        SampleNoise(noise, r);
        Transform(noise[..(K * N)]);

        // u = A^T y + e1. Row i of the transposed matrix is column i of A.
        ReadOnlySpan<byte> rho = encapsulationKey[VectorSize..];
        Span<int> sums = stackalloc int[N];
        Span<short> entry = stackalloc short[N];
        Span<short> result = stackalloc short[N];
        for (int i = 0; i < K; i++)
        {
            sums.Clear();
            for (int j = 0; j < K; j++)
            {
                MlKemPoly.SampleNtt(entry, rho, i, j);
                MlKemNtt.MultiplyAdd(sums, entry, Polynomial(noise, j));
            }

            MlKemNtt.ReduceSums(result, sums);
            MlKemNtt.Inverse(result);
            Add(result, Polynomial(noise, K + i));
            MlKemNtt.Reduce(result);
            MlKemPoly.Compress(result, UBits);
            MlKemPoly.Encode(result, UBits, ciphertext.Slice(i * CompressedUSize, CompressedUSize));
        }

        // v = t^T y + e2 + the message.
        sums.Clear();
        for (int j = 0; j < K; j++)
        {
            MlKemPoly.Decode(entry, KeyBits, encapsulationKey.Slice(j * PolynomialSize, PolynomialSize));
            MlKemNtt.MultiplyAdd(sums, entry, Polynomial(noise, j));
        }

        MlKemNtt.ReduceSums(result, sums);
        MlKemNtt.Inverse(result);
        Add(result, Polynomial(noise, 2 * K));
        MlKemPoly.AddMessage(result, m);
        MlKemNtt.Reduce(result);
        MlKemPoly.Compress(result, VBits);
        MlKemPoly.Encode(result, VBits, ciphertext[(K * CompressedUSize)..]);

        Clear(noise);
        Clear(sums);
        Clear(result);
    }

    // K-PKE.Decrypt with the encoded vector s.
    private static void Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext, Span<byte> m)
    {
        // w = v - s^T u.
        Span<int> sums = stackalloc int[N];
        Span<short> s = stackalloc short[N];
        Span<short> u = stackalloc short[N];
        Span<short> v = stackalloc short[N];
        Span<short> w = stackalloc short[N];
        sums.Clear();
        for (int i = 0; i < K; i++)
        {
            MlKemPoly.Decode(u, UBits, ciphertext.Slice(i * CompressedUSize, CompressedUSize));
            MlKemPoly.Decompress(u, UBits);
            Transform(u);
            MlKemPoly.Decode(s, KeyBits, key.Slice(i * PolynomialSize, PolynomialSize));
            MlKemNtt.MultiplyAdd(sums, s, u);
        }

        MlKemNtt.ReduceSums(w, sums);
        MlKemNtt.Inverse(w);
        MlKemPoly.Decode(v, VBits, ciphertext[(K * CompressedUSize)..]);
        MlKemPoly.Decompress(v, VBits);
        for (int j = 0; j < N; j++)
        {
            w[j] = (short)(v[j] - w[j]);
        }

        MlKemNtt.Reduce(w);
        MlKemPoly.ToMessage(w, m);

        Clear(sums);
        Clear(s);
        Clear(w);
    }

    // Noise polynomials from PRF(seed, 0), PRF(seed, 1) and so on.
    private static void SampleNoise(Span<short> polynomials, ReadOnlySpan<byte> seed)
    {
        Span<byte> input = stackalloc byte[SeedSize + 1];
        Span<byte> random = stackalloc byte[N / 2];
        seed.CopyTo(input);
        for (int nonce = 0; nonce < polynomials.Length / N; nonce++)
        {
            input[SeedSize] = (byte)nonce;
            Keccak.Shake256(input, random);
            MlKemPoly.SampleCbd(Polynomial(polynomials, nonce), random);
        }

        CryptographicOperations.ZeroMemory(input);
        CryptographicOperations.ZeroMemory(random);
    }

    // Transforms each polynomial, and reduces it to what MultiplyAdd takes.
    private static void Transform(Span<short> polynomials)
    {
        for (int i = 0; i < polynomials.Length / N; i++)
        {
            MlKemNtt.Forward(Polynomial(polynomials, i));
        }

        MlKemNtt.Reduce(polynomials);
    }

    private static void Add(Span<short> r, ReadOnlySpan<short> a)
    {
        for (int j = 0; j < N; j++)
        {
            r[j] = (short)(r[j] + a[j]);
        }
    }

    // Copies the secret when the flag is set and the rejection when it is not, through a mask made of the flag's byte.
    private static void Select(Span<byte> destination, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> rejection, bool isSame)
    {
        int mask = -Unsafe.BitCast<bool, byte>(isSame);
        for (int i = 0; i < destination.Length; i++)
        {
            destination[i] = (byte)((secret[i] & mask) | (rejection[i] & ~mask));
        }
    }

    private static Span<short> Polynomial(Span<short> vector, int i) => vector.Slice(i * N, N);

    private static void Clear<T>(Span<T> values)
        where T : unmanaged => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(values));

    private static void RequireLength(
        ReadOnlySpan<byte> value,
        int length,
        [CallerArgumentExpression(nameof(value))] string? name = null
    )
    {
        if (value.Length != length)
        {
            throw new ArgumentException($"The value takes {length} bytes.", name);
        }
    }
}
