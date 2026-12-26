using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The server's half of each key exchange method, straight over the kernels and .NET and not over the client's method classes,
// so that a mistake of theirs does not meet its own mirror image here. A client value that no correct client sends is a
// RemoteProtocolException.
[Experimental("DRREMOTE001")]
internal static class PeerKeyAgreement
{
    private const int KemKeySize = 1184;
    private const int KemCiphertextSize = 1088;
    private const int KemSecretSize = 32;
    private const int CurveKeySize = 32;

    // The group that a method in a finite field computes in, which is `named` where the server names it. Null: the method is none
    // of these.
    public static DiffieHellmanGroup? GroupOf(SshKeyExchangeAlgorithm algorithm, DiffieHellmanGroup named) =>
        algorithm switch
        {
            SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1 or SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256 =>
                DiffieHellmanGroup.Group14,
            SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512 => DiffieHellmanGroup.Group16,
            SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512 => DiffieHellmanGroup.Group18,
            SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256 => named,
            _ => null,
        };

    // The hash of the method, Q_S or f, and K as the exchange hash and the derivation take it, encoded. The group is what GroupOf
    // says of the method, and e and f are numbers of it, the most significant byte first.
    public static (HashAlgorithmName Hash, byte[] ServerValue, byte[] Secret) Answer(
        SshKeyExchangeAlgorithm algorithm,
        DiffieHellmanGroup? group,
        ReadOnlySpan<byte> clientValue
    ) =>
        algorithm switch
        {
            SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1 => AnswerInField(group!, HashAlgorithmName.SHA1, clientValue),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256 or SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256 =>
                AnswerInField(group!, HashAlgorithmName.SHA256, clientValue),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512 or SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512 =>
                AnswerInField(group!, HashAlgorithmName.SHA512, clientValue),
            SshKeyExchangeAlgorithm.MLKem768X25519Sha256 => AnswerHybrid(clientValue),
            SshKeyExchangeAlgorithm.Curve25519Sha256 or SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh => AnswerCurve(
                clientValue
            ),
            SshKeyExchangeAlgorithm.EcdhNistP256 => AnswerEcdh(
                ECCurve.NamedCurves.nistP256,
                32,
                HashAlgorithmName.SHA256,
                clientValue
            ),
            SshKeyExchangeAlgorithm.EcdhNistP384 => AnswerEcdh(
                ECCurve.NamedCurves.nistP384,
                48,
                HashAlgorithmName.SHA384,
                clientValue
            ),
            SshKeyExchangeAlgorithm.EcdhNistP521 => AnswerEcdh(
                ECCurve.NamedCurves.nistP521,
                66,
                HashAlgorithmName.SHA512,
                clientValue
            ),
            _ => throw new UnreachableException(),
        };

    // draft-ietf-sshm-mlkem-hybrid-kex: ML-KEM's part comes first in both values, and K is the hash of both secrets as a
    // string.
    private static (HashAlgorithmName, byte[], byte[]) AnswerHybrid(ReadOnlySpan<byte> clientValue)
    {
        Require(clientValue.Length == KemKeySize + CurveKeySize, "the hybrid value has another length than 1,216 bytes");
        byte[] serverValue = new byte[KemCiphertextSize + CurveKeySize];
        byte[] secrets = new byte[KemSecretSize + CurveKeySize];
        Require(
            MlKem768KeyPair.TryEncapsulate(
                clientValue[..KemKeySize],
                serverValue.AsSpan(0, KemCiphertextSize),
                secrets.AsSpan(0, KemSecretSize)
            ),
            "the ML-KEM key does not pass its checks"
        );
        AgreeOnCurve(clientValue[KemKeySize..], serverValue.AsSpan(KemCiphertextSize), secrets.AsSpan(KemSecretSize));
        using var secret = new WireBuffer();
        secret.WriteString(SHA256.HashData(secrets));
        return (HashAlgorithmName.SHA256, serverValue, secret.Span.ToArray());
    }

    // RFC 8731: K is an mpint out of the 32 bytes, read as a big-endian number.
    private static (HashAlgorithmName, byte[], byte[]) AnswerCurve(ReadOnlySpan<byte> clientValue)
    {
        Require(clientValue.Length == CurveKeySize, "the X25519 key has another length than 32 bytes");
        byte[] serverValue = new byte[CurveKeySize];
        byte[] shared = new byte[CurveKeySize];
        AgreeOnCurve(clientValue, serverValue, shared);
        using var secret = new WireBuffer();
        secret.WriteUnsignedMpint(shared);
        return (HashAlgorithmName.SHA256, serverValue, secret.Span.ToArray());
    }

    private static void AgreeOnCurve(ReadOnlySpan<byte> clientKey, Span<byte> serverKey, Span<byte> shared)
    {
        Span<byte> privateKey = stackalloc byte[CurveKeySize];
        X25519.GeneratePrivateKey(privateKey);
        X25519.PublicKey(privateKey, serverKey);
        Require(X25519.TryAgree(privateKey, clientKey, shared), "the X25519 key is a point of small order");
    }

    // RFC 5656 section 4: uncompressed points, and K is the x coordinate of the shared one as an mpint.
    private static (HashAlgorithmName, byte[], byte[]) AnswerEcdh(
        ECCurve curve,
        int fieldSize,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> clientValue
    )
    {
        Require(
            clientValue.Length == 1 + (2 * fieldSize) && clientValue[0] == 4,
            "the ECDH value is no uncompressed point of its curve"
        );
        var clientPoint = new ECPoint
        {
            X = clientValue.Slice(1, fieldSize).ToArray(),
            Y = clientValue[(1 + fieldSize)..].ToArray(),
        };
        using ECDiffieHellman own = ECDiffieHellman.Create(curve);
        ECPoint ownPoint = own.ExportParameters(includePrivateParameters: false).Q;
        using var secret = new WireBuffer();
        try
        {
            using ECDiffieHellman client = ECDiffieHellman.Create(new ECParameters { Curve = curve, Q = clientPoint });
            using ECDiffieHellmanPublicKey clientKey = client.PublicKey;
            secret.WriteUnsignedMpint(own.DeriveRawSecretAgreement(clientKey));
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            // Each platform has a word of its own for a point that is off the curve.
            throw Wrong("the ECDH value is no point of its curve", e);
        }

        return (hash, [4, .. ownPoint.X!, .. ownPoint.Y!], secret.Span.ToArray());
    }

    // RFC 4253 section 8: f = g^y mod p and K = e^y mod p, an mpint. The kernel refuses an e outside of 1 < e < p - 1, as
    // RFC 8268 section 4 demands, and a K that anybody could name.
    private static (HashAlgorithmName, byte[], byte[]) AnswerInField(
        DiffieHellmanGroup group,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> clientValue
    )
    {
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] serverValue = new byte[group.ModulusSize];
        byte[] shared = new byte[group.ModulusSize];
        group.GeneratePrivateKey(privateKey);
        Require(group.TryAgree(privateKey, clientValue, shared), "the Diffie-Hellman value is outside of its group or of no use");
        group.PublicKey(privateKey, serverValue);
        using var secret = new WireBuffer();
        secret.WriteUnsignedMpint(shared);
        return (hash, serverValue, secret.Span.ToArray());
    }

    private static void Require(bool isRight, string fault)
    {
        if (!isRight)
        {
            throw Wrong(fault);
        }
    }

    private static RemoteProtocolException Wrong(string fault, Exception? innerException = null) =>
        new($"The client's key exchange message is wrong: {fault}.", null, innerException) { CodeToSend = 3 };
}
