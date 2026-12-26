using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

// An RSA key, whose private half the platform holds.
[Experimental("DRREMOTE001")]
internal sealed class SshPrivateKeyRsa : SshPrivateKeyMaterial
{
    private readonly RSA _key;

    private SshPrivateKeyRsa(SshPublicKey publicKey, RSA key)
        : base(publicKey) => _key = key;

    // Big-endian numbers, with or without leading zeros; inverseQ is q^-1 mod p. The other two numbers the platform asks for,
    // which some formats have and others have not, are always worked out here.
    public static SshPrivateKeyRsa Create(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> exponent,
        ReadOnlySpan<byte> d,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q,
        ReadOnlySpan<byte> inverseQ
    )
    {
        modulus = modulus.TrimStart((byte)0);
        exponent = exponent.TrimStart((byte)0);

        // The public half goes first, because reading it bounds the modulus, and the modulus bounds the numbers below.
        SshPublicKey publicKey = PublicKeyOf(modulus, exponent);
        int size = modulus.Length;
        int half = (size + 1) / 2;
        using SecretBuffer wholeD = SecretBuffer.Padded(d, size);
        using SecretBuffer firstPrime = SecretBuffer.Padded(p, half);
        using SecretBuffer secondPrime = SecretBuffer.Padded(q, half);
        using SecretBuffer inverse = SecretBuffer.Padded(inverseQ, half);
        using var dp = new SecretBuffer(half);
        using var dq = new SecretBuffer(half);
        try
        {
            RsaExponents.Derive(wholeD.Span, firstPrime.Span, secondPrime.Span, dp.Span, dq.Span);
            if (!RsaExponents.Match(exponent, firstPrime.Span, secondPrime.Span, dp.Span, dq.Span, inverse.Span))
            {
                throw KeyFileErrors.Malformed("The numbers of the RSA key do not belong together.");
            }

            var parameters = new RSAParameters
            {
                Modulus = modulus.ToArray(),
                Exponent = exponent.ToArray(),
                D = wholeD.Bytes,
                P = firstPrime.Bytes,
                Q = secondPrime.Bytes,
                DP = dp.Bytes,
                DQ = dq.Bytes,
                InverseQ = inverse.Bytes,
            };
            return new SshPrivateKeyRsa(publicKey, RSA.Create(parameters));
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            throw KeyFileErrors.Malformed("The numbers of the key are no RSA key that this system takes.", e);
        }
    }

    public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob) =>
        blob.WriteString(
            algorithm == SshSignatureAlgorithm.RsaSha1
                ? RsaSha1Signatures.Sign(_key, data)
                : _key.SignData(data, SshPublicKeyRsa.HashOf(algorithm), RSASignaturePadding.Pkcs1)
        );

    public override void Dispose() => _key.Dispose();

    private static SshPublicKey PublicKeyOf(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> exponent)
    {
        using var blob = new WireBuffer();
        blob.WriteText(SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.RsaSha512));
        blob.WriteUnsignedMpint(exponent);
        blob.WriteUnsignedMpint(modulus);
        return SshPublicKey.FromBlob(blob.Span);
    }
}
