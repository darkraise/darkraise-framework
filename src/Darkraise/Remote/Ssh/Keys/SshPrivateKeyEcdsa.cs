using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

// An ECDSA key over one of the three NIST curves. The platform holds its private half and makes its nonces.
[Experimental("DRREMOTE001")]
internal sealed class SshPrivateKeyEcdsa : SshPrivateKeyMaterial
{
    private readonly ECDsa _key;
    private readonly HashAlgorithmName _hash;

    private SshPrivateKeyEcdsa(SshPublicKey publicKey, ECDsa key, HashAlgorithmName hash)
        : base(publicKey)
    {
        _key = key;
        _hash = hash;
    }

    // d is a big-endian number of any length that fits the curve. An empty point is one that the file does not hold, as SEC 1
    // allows: the platform then derives it from d.
    public static SshPrivateKeyEcdsa Create(SshCurve curve, ReadOnlySpan<byte> point, ReadOnlySpan<byte> d)
    {
        ECPoint q = default;
        if (!point.IsEmpty && !curve.TryReadPoint(point, out q))
        {
            throw KeyFileErrors.Malformed($"The public half of the key is no uncompressed point of {curve.Name}.");
        }

        ECDsa key = Import(curve, q, d);
        try
        {
            if (point.IsEmpty)
            {
                q = key.ExportParameters(includePrivateParameters: false).Q;
            }

            return new SshPrivateKeyEcdsa(PublicKeyOf(curve, q), key, curve.Hash);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob)
    {
        // r and s, each at the length of the field; on the wire they are two mpints inside the string (RFC 5656 section 3.1.2).
        byte[] signature = _key.SignData(data, _hash, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        int half = signature.Length / 2;
        using var numbers = new WireBuffer();
        numbers.WriteUnsignedMpint(signature.AsSpan(0, half));
        numbers.WriteUnsignedMpint(signature.AsSpan(half));
        blob.WriteString(numbers.Span);
    }

    public override void Dispose() => _key.Dispose();

    // Each platform has an exception of its own for numbers that make no key.
    private static ECDsa Import(SshCurve curve, ECPoint q, ReadOnlySpan<byte> d)
    {
        using SecretBuffer number = SecretBuffer.Padded(d, curve.FieldSize);
        try
        {
            return ECDsa.Create(
                new ECParameters
                {
                    Curve = curve.Curve,
                    Q = q,
                    D = number.Bytes,
                }
            );
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            throw KeyFileErrors.Malformed($"The numbers of the key are no {curve.Name} key that this system takes.", e);
        }
    }

    private static SshPublicKey PublicKeyOf(SshCurve curve, ECPoint q)
    {
        using var blob = new WireBuffer();
        blob.WriteText($"ecdsa-sha2-{curve.Name}");
        blob.WriteText(curve.Name);
        blob.WriteString(SshCurve.WritePoint(q));
        return SshPublicKey.FromBlob(blob.Span);
    }
}
