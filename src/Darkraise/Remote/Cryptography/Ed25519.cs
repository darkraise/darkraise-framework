using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// Ed25519 of RFC 8032 section 5.1, the signature of SSH's ssh-ed25519 keys. A private key is its seed, 32 random bytes. The time
// of PublicKey and Sign depends on no secret. Verify works on public values and takes the time they need.
internal static class Ed25519
{
    public const int SeedSize = 32;
    public const int PublicKeySize = 32;
    public const int SignatureSize = 64;

    public static void PublicKey(ReadOnlySpan<byte> seed, Span<byte> publicKey)
    {
        CheckLength(seed, SeedSize, nameof(seed));
        CheckLength(publicKey, PublicKeySize, nameof(publicKey));
        Span<byte> expanded = stackalloc byte[SHA512.HashSizeInBytes];
        Span<uint> a = stackalloc uint[Ed25519Scalar.LimbCount];
        try
        {
            Expand(seed, expanded, a);
            EncodeMultipleOfBase(a, publicKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expanded);
            Ed25519Scalar.Clear(a);
        }
    }

    // The public key has to be the seed's, the one PublicKey gives. That is not checked here, because it costs as much as the
    // signature: whoever loads a key checks it once. The key is part of what is hashed, and two signatures of one message with
    // one seed and two public keys give the private scalar away.
    public static void Sign(
        ReadOnlySpan<byte> seed,
        ReadOnlySpan<byte> publicKey,
        ReadOnlySpan<byte> message,
        Span<byte> signature
    )
    {
        CheckLength(seed, SeedSize, nameof(seed));
        CheckLength(publicKey, PublicKeySize, nameof(publicKey));
        CheckLength(signature, SignatureSize, nameof(signature));
        Span<byte> expanded = stackalloc byte[SHA512.HashSizeInBytes];
        Span<uint> a = stackalloc uint[Ed25519Scalar.LimbCount];
        Span<uint> r = stackalloc uint[Ed25519Scalar.LimbCount];
        try
        {
            Expand(seed, expanded, a);
            using IncrementalHash sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
            sha512.AppendData(expanded[32..]);
            sha512.AppendData(message);
            ToScalar(sha512, r);
            Span<byte> encodedR = stackalloc byte[Ed25519Point.EncodedSize];
            EncodeMultipleOfBase(r, encodedR);

            sha512.AppendData(encodedR);
            sha512.AppendData(publicKey);
            sha512.AppendData(message);
            Span<uint> k = stackalloc uint[Ed25519Scalar.LimbCount];
            ToScalar(sha512, k);
            Span<uint> s = stackalloc uint[Ed25519Scalar.LimbCount];
            Ed25519Scalar.MultiplyAdd(k, a, r, s);
            encodedR.CopyTo(signature);
            Ed25519Scalar.Write(s, signature[32..]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expanded);
            Ed25519Scalar.Clear(a);
            Ed25519Scalar.Clear(r);
        }
    }

    // False for a signature that does not hold, for one whose scalar is not below the order, and for 32 bytes that are no
    // point's encoding. R is not decoded: the encoding of s * B - k * A is compared with its bytes, as OpenSSH does.
    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        CheckLength(publicKey, PublicKeySize, nameof(publicKey));
        CheckLength(signature, SignatureSize, nameof(signature));
        ReadOnlySpan<byte> encodedR = signature[..32];
        Span<uint> s = stackalloc uint[Ed25519Scalar.LimbCount];
        Ed25519Scalar.Read(signature[32..], s);
        if (!Ed25519Scalar.IsReduced(s) || !Ed25519Point.TryDecode(publicKey, out Ed25519Point a))
        {
            return false;
        }

        using IncrementalHash sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        sha512.AppendData(encodedR);
        sha512.AppendData(publicKey);
        sha512.AppendData(message);
        Span<uint> k = stackalloc uint[Ed25519Scalar.LimbCount];
        ToScalar(sha512, k);
        Ed25519Point.SubtractMultiple(s, k, a, out Ed25519Point r);
        Span<byte> expected = stackalloc byte[Ed25519Point.EncodedSize];
        r.Encode(expected);
        return expected.SequenceEqual(encodedR);
    }

    // The hash of the seed: its first half gives the private scalar, and its second half goes into every nonce.
    private static void Expand(ReadOnlySpan<byte> seed, Span<byte> expanded, Span<uint> scalar)
    {
        SHA512.HashData(seed, expanded);
        expanded[0] &= 248;
        expanded[31] &= 127;
        expanded[31] |= 64;
        Ed25519Scalar.Read(expanded, scalar);
    }

    // The hash of what was appended, modulo the order of the base point.
    private static void ToScalar(IncrementalHash sha512, Span<uint> scalar)
    {
        Span<byte> hash = stackalloc byte[SHA512.HashSizeInBytes];
        sha512.GetHashAndReset(hash);
        Ed25519Scalar.Reduce(hash, scalar);
        CryptographicOperations.ZeroMemory(hash);
    }

    private static void EncodeMultipleOfBase(ReadOnlySpan<uint> scalar, Span<byte> encoded)
    {
        Ed25519Point.MultiplyBase(scalar, out Ed25519Point point);
        point.Encode(encoded);
        point.Clear();
    }

    private static void CheckLength(ReadOnlySpan<byte> span, int length, string name)
    {
        if (span.Length != length)
        {
            throw new ArgumentException($"The value takes {length} bytes.", name);
        }
    }
}
