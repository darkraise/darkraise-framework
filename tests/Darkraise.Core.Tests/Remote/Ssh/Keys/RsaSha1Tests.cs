using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// RSA with SHA-1, which goes by the name ssh-rsa as the type of the key does (RFC 4253 section 6.6). The tests need a system
// that takes such signatures, as Windows, macOS and Ubuntu do and RHEL 9 does not.
public sealed class RsaSha1Tests
{
    // A key of 1,039 bits and its signature over Message. Python computed both by RFC 8017 section 8.2.1, with a private half
    // that nobody has kept.
    private const string OddKey =
        "AAAAB3NzaC1yc2EAAAADAQABAAAAglE+xZ5iFhUCQKJADFf7PzJ48yK+p5mk2nDnioj1EJ29sEnuhaJYllG37ZyY3bozLsj16eUG4xvO"
        + "tBg05oF2636YfhWCDJoP4cSscJLzw0tZr/L3SMiFMKgZ08cKc51lCothQga3wMqHv4DEPZQhIGru8OBWAsGP8bb3EmRE5qTb2cU=";
    private const string OddSignature =
        "AAAAB3NzaC1yc2EAAACCJM79GC4SHOiyKiYFmLi66G7wRi54hsvT7NHcZOuYr8bPJn+RPpLN4XFN9nyTI4IolJUhnAKCL3gw+u3T32B7"
        + "p0WXbO/3Rxw+SK1TqhX3dGDIQRAZ9tdmeILeEPZXHOu8Y6gmVsoOnlVLpAOJUEKCkaoTvcHQIYbakdISjho2l0W3iQ==";

    // The name of the algorithm and the length of the number, which stand in front of the number in a signature blob.
    private const int HeadSize = 4 + 7 + 4;

    private static readonly byte[] Message = "a message of the login test\n"u8.ToArray();

    [Fact]
    public void A_signature_under_a_key_of_an_odd_size_holds_and_none_of_its_bits_may_change()
    {
        SshPublicKey key = SshPublicKey.FromBlob(Convert.FromBase64String(OddKey));
        byte[] signature = Convert.FromBase64String(OddSignature);
        Assert.Equal(1039, key.KeySize);
        Assert.Equal(HeadSize + 130, signature.Length);

        Assert.True(key.Verify(SshSignatureAlgorithm.RsaSha1, Message, signature));
        Assert.False(key.Verify(SshSignatureAlgorithm.RsaSha1, Message.AsSpan(1), signature));
        Assert.False(key.Verify(SshSignatureAlgorithm.RsaSha1, Message, [.. signature, 0]));
        List<int> held = [];
        for (int i = 0; i < signature.Length; i++)
        {
            byte[] flipped = [.. signature];
            flipped[i] ^= (byte)(1 << (i % 8));
            if (key.Verify(SshSignatureAlgorithm.RsaSha1, Message, flipped))
            {
                held.Add(i);
            }
        }

        Assert.Empty(held);
    }

    // Undone with the public half: the padding of RFC 8017 section 9.2, the name of SHA-1 there, and the hash.
    [Fact]
    public void A_key_signs_the_hash_of_SHA1_under_the_name_ssh_rsa()
    {
        SshPrivateKey key = PeerKeys.Rsa1024Host;
        var modulus = new BigInteger(key.PublicKey.Blob.Span[^128..], isUnsigned: true, isBigEndian: true);

        byte[] signature = key.Sign(SshSignatureAlgorithm.RsaSha1, Message);

        byte[] head = [.. KeyWire.Text("ssh-rsa"), 0, 0, 0, 128];
        Assert.Equal(head, signature[..HeadSize]);
        var number = new BigInteger(signature.AsSpan(HeadSize), isUnsigned: true, isBigEndian: true);
        byte[] opened = BigInteger.ModPow(number, 65_537, modulus).ToByteArray(isUnsigned: true, isBigEndian: true);
        byte[] expected =
        [
            1,
            .. Enumerable.Repeat((byte)0xFF, 90),
            0,
            .. Convert.FromHexString("3021300906052B0E03021A05000414"),
            .. CryptographicOperations.HashData(HashAlgorithmName.SHA1, Message),
        ];
        Assert.Equal(expected, opened);
        Assert.True(key.PublicKey.Verify(SshSignatureAlgorithm.RsaSha1, Message, signature));
    }

    // A server that has agreed on rsa-sha2-256 does not get away with SHA-1, whatever name stands in front of the number.
    [Fact]
    public void The_algorithm_that_is_asked_about_decides()
    {
        SshPrivateKey key = PeerKeys.Rsa1024Host;
        SshSignatureAlgorithm[] algorithms =
        [
            SshSignatureAlgorithm.RsaSha512,
            SshSignatureAlgorithm.RsaSha256,
            SshSignatureAlgorithm.RsaSha1,
        ];
        Assert.Equal(algorithms, key.PublicKey.SignatureAlgorithms.ToArray());

        foreach (SshSignatureAlgorithm made in algorithms)
        {
            byte[] signature = key.Sign(made, Message);
            byte[] number = signature[^128..];
            foreach (SshSignatureAlgorithm asked in algorithms)
            {
                string name = SshSignatureAlgorithms.NameOf(asked);
                byte[] renamed = [.. KeyWire.Text(name), .. KeyWire.Field(number)];
                Assert.True(key.PublicKey.Verify(asked, Message, signature) == (asked == made), $"{made} as {asked}");
                Assert.True(key.PublicKey.Verify(asked, Message, renamed) == (asked == made), $"{made} under the name {name}");
            }
        }
    }

    // Moduli that are no product of two primes, which a platform may refuse in its own way.
    [Fact]
    public void A_key_that_nobody_made_answers_and_does_not_blame_the_system()
    {
        (BigInteger Exponent, BigInteger Modulus)[] numbers =
        [
            (3, (BigInteger.One << 1023) + 1),
            (3, (BigInteger.One << 1024) - 1),
            (65_537, (BigInteger.One << 1024) + 1),
        ];
        foreach ((BigInteger exponent, BigInteger modulus) in numbers)
        {
            SshPublicKey key = SshPublicKey.FromBlob(KeyWire.Rsa(exponent, modulus));
            foreach (byte[] number in new byte[][] { [], [1], new byte[128], [.. Enumerable.Repeat((byte)0xFF, 128)] })
            {
                byte[] signature = [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(number)];
                Assert.False(key.Verify(SshSignatureAlgorithm.RsaSha1, Message, signature), $"{key} with {number.Length} bytes");
            }
        }
    }

    // OpenSSH takes no shorter key either. A policy may ask for a longer one, and none for a shorter.
    [Fact]
    public void A_key_below_1024_bits_is_none()
    {
        Assert.Equal(1024, SshPublicKey.FromBlob(KeyWire.Rsa(65_537, (BigInteger.One << 1023) + 1)).KeySize);
        SshKeyException error = Assert.Throws<SshKeyException>(() =>
            SshPublicKey.FromBlob(KeyWire.Rsa(65_537, (BigInteger.One << 1022) + 1))
        );
        Assert.Equal(SshKeyError.Malformed, error.Reason);
    }

    // The signature is right, and still says nothing: a certificate of another content with the same hash may exist.
    [Fact]
    public void A_certificate_that_its_authority_signed_with_SHA1_loads_unverified()
    {
        SshPrivateKey authority = PeerKeys.RsaHost;
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, authority)
        {
            SignsWith = SshSignatureAlgorithm.RsaSha1,
        }.Certificate();

        ReadOnlySpan<byte> blob = certificate.Blob.Span;
        int length = HeadSize + 256;
        Assert.True(authority.PublicKey.Verify(SshSignatureAlgorithm.RsaSha1, blob[..^(4 + length)], blob[^length..]));
        Assert.False(certificate.IsSignatureVerified);
        Assert.DoesNotContain(SshSignatureAlgorithm.RsaSha1, SshSignatureAlgorithms.ForCertificates);
    }

    // RHEL 9 and Fedora: OpenSSL knows the hash and lets nobody sign with it. Only a system that refuses a key of its own too is
    // to blame.
    [Fact]
    public void A_system_that_refuses_SHA1_is_named_and_one_that_signs_keeps_its_exception()
    {
        using var key = new RefusingRsa();
        Func<bool>?[] signs = [static () => true, null];
        Func<Func<bool>?, object>[] uses =
        [
            system => RsaSha1Signatures.Sign(key, Message, system),
            system => RsaSha1Signatures.Verify(key, Message, new byte[256], system),
        ];
        foreach (Func<Func<bool>?, object> use in uses)
        {
            SshKeyException refused = Assert.Throws<SshKeyException>(() => use(static () => false));
            Assert.Equal(SshKeyError.Unsupported, refused.Reason);
            Assert.False(refused.IsTransient);
            Assert.Contains("cryptographic policy of this system", refused.Message, StringComparison.Ordinal);
            Assert.Equal(RefusingRsa.Reason, Assert.IsType<CryptographicException>(refused.InnerException).Message);

            foreach (Func<bool>? system in signs)
            {
                CryptographicException kept = Assert.Throws<CryptographicException>(() => use(system));
                Assert.Equal(RefusingRsa.Reason, kept.Message);
            }
        }
    }

    // A key answers false to whatever the platform throws at a peer's bytes. The refusal of the system is not the peer's doing and
    // has to come out, or a login and a handshake would call an honest server's signature a forged one.
    [Fact]
    public void The_refusal_of_a_system_leaves_a_public_key_and_no_other_exception_does()
    {
        using var refusing = new RefusingRsa();
        byte[] blob = [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(new byte[256])];

        SshPublicKey refused = KeyOf(new RsaUnderPolicy(refusing, static () => false));
        SshKeyException error = Assert.Throws<SshKeyException>(() =>
            refused.Verify(SshSignatureAlgorithm.RsaSha1, Message, blob)
        );
        Assert.Equal(SshKeyError.Unsupported, error.Reason);

        SshPublicKey answered = KeyOf(new RsaUnderPolicy(refusing, static () => true));
        Assert.False(answered.Verify(SshSignatureAlgorithm.RsaSha1, Message, blob));
    }

    // Whoever reads that a signature is forged looks for an attacker. On such a system there is none: nobody has looked at it.
    [Fact]
    public void A_host_whose_signature_the_system_does_not_check_is_not_said_to_have_forged_it()
    {
        using var refusing = new RefusingRsa();
        byte[] blob = [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(new byte[256])];
        var endpoint = new RemoteEndpoint("host.test", 22);

        RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() => IsSigned(systemSigns: false));

        Assert.StartsWith("The server's signature could not be checked. ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("cryptographic policy of this system", refused.Message, StringComparison.Ordinal);
        Assert.Equal(endpoint, refused.Endpoint);
        Assert.Equal(3, refused.CodeToSend);
        Assert.Equal(SshKeyError.Unsupported, Assert.IsType<SshKeyException>(refused.InnerException).Reason);
        Assert.False(IsSigned(systemSigns: true));

        bool IsSigned(bool systemSigns) =>
            SshTransportExchange.IsSigned(
                KeyOf(new RsaUnderPolicy(refusing, () => systemSigns)),
                SshSignatureAlgorithm.RsaSha1,
                Message,
                blob,
                endpoint
            );
    }

    [Fact]
    public void The_system_is_not_asked_while_nothing_fails()
    {
        using RSA key = RSA.Create(1024);
        int asked = 0;
        byte[] number = RsaSha1Signatures.Sign(key, Message, Count);
        Assert.True(RsaSha1Signatures.Verify(key, Message, number, Count));
        Assert.False(RsaSha1Signatures.Verify(key, Message.AsSpan(1), number, Count));
        Assert.Equal(0, asked);

        bool Count()
        {
            asked++;
            return false;
        }
    }

    private static SshPublicKey KeyOf(SshPublicKeyMaterial material) =>
        NewPublicKey("ssh-rsa", [], SshSignatureAlgorithms.OfKeyType("ssh-rsa"), material);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern SshPublicKey NewPublicKey(
        string keyType,
        byte[] blob,
        IReadOnlyList<SshSignatureAlgorithm> signatureAlgorithms,
        SshPublicKeyMaterial? material
    );

    // The numbers of an RSA key on a system that a test makes up.
    private sealed class RsaUnderPolicy(RSA key, Func<bool> systemSigns) : SshPublicKeyMaterial
    {
        public override int KeySize => key.KeySize;

        public override bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature) =>
            RsaSha1Signatures.Verify(key, data, ReadSingleString(signature), systemSigns);
    }
}

// An RSA key on a system whose cryptographic policy has no SHA-1 for signatures. It hashes there all the same.
internal sealed class RefusingRsa : RSA
{
    public const string Reason = "invalid digest";

    public RefusingRsa() => KeySizeValue = 2048;

    public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
        throw new CryptographicException(Reason);

    public override bool TrySignHash(
        ReadOnlySpan<byte> hash,
        Span<byte> destination,
        HashAlgorithmName hashAlgorithm,
        RSASignaturePadding padding,
        out int bytesWritten
    ) => throw new CryptographicException(Reason);

    public override bool VerifyHash(
        byte[] hash,
        byte[] signature,
        HashAlgorithmName hashAlgorithm,
        RSASignaturePadding padding
    ) => throw new CryptographicException(Reason);

    public override bool VerifyHash(
        ReadOnlySpan<byte> hash,
        ReadOnlySpan<byte> signature,
        HashAlgorithmName hashAlgorithm,
        RSASignaturePadding padding
    ) => throw new CryptographicException(Reason);

    public override RSAParameters ExportParameters(bool includePrivateParameters) => throw new NotSupportedException();

    public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();

    protected override bool TryHashData(
        ReadOnlySpan<byte> data,
        Span<byte> destination,
        HashAlgorithmName hashAlgorithm,
        out int bytesWritten
    ) => CryptographicOperations.TryHashData(hashAlgorithm, data, destination, out bytesWritten);
}
