using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Keys;

public sealed class SshPublicKeyTests
{
    private static readonly (SshSignatureAlgorithm Algorithm, string Name, string KeyType)[] Names =
    [
        (SshSignatureAlgorithm.Ed25519, "ssh-ed25519", "ssh-ed25519"),
        (SshSignatureAlgorithm.EcdsaNistP256, "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256"),
        (SshSignatureAlgorithm.EcdsaNistP384, "ecdsa-sha2-nistp384", "ecdsa-sha2-nistp384"),
        (SshSignatureAlgorithm.EcdsaNistP521, "ecdsa-sha2-nistp521", "ecdsa-sha2-nistp521"),
        (SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512", "ssh-rsa"),
        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256", "ssh-rsa"),
        (SshSignatureAlgorithm.SecurityKeyEd25519, "sk-ssh-ed25519@openssh.com", "sk-ssh-ed25519@openssh.com"),
        (
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            "sk-ecdsa-sha2-nistp256@openssh.com",
            "sk-ecdsa-sha2-nistp256@openssh.com"
        ),
        (SshSignatureAlgorithm.RsaSha1, "ssh-rsa", "ssh-rsa"),
    ];

    // Those of PROTOCOL.certkeys and PROTOCOL.u2f of OpenSSH: the name that is negotiated and requested, the type of the key
    // that is certified, and the type inside the certificate's blob.
    private static readonly (SshSignatureAlgorithm Algorithm, string Name, string KeyType, string Type)[] Certificates =
    [
        (SshSignatureAlgorithm.Ed25519, "ssh-ed25519-cert-v01@openssh.com", "ssh-ed25519", "ssh-ed25519-cert-v01@openssh.com"),
        (
            SshSignatureAlgorithm.EcdsaNistP256,
            "ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "ecdsa-sha2-nistp256",
            "ecdsa-sha2-nistp256-cert-v01@openssh.com"
        ),
        (
            SshSignatureAlgorithm.EcdsaNistP384,
            "ecdsa-sha2-nistp384-cert-v01@openssh.com",
            "ecdsa-sha2-nistp384",
            "ecdsa-sha2-nistp384-cert-v01@openssh.com"
        ),
        (
            SshSignatureAlgorithm.EcdsaNistP521,
            "ecdsa-sha2-nistp521-cert-v01@openssh.com",
            "ecdsa-sha2-nistp521",
            "ecdsa-sha2-nistp521-cert-v01@openssh.com"
        ),
        (SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512-cert-v01@openssh.com", "ssh-rsa", "ssh-rsa-cert-v01@openssh.com"),
        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256-cert-v01@openssh.com", "ssh-rsa", "ssh-rsa-cert-v01@openssh.com"),
        (
            SshSignatureAlgorithm.SecurityKeyEd25519,
            "sk-ssh-ed25519-cert-v01@openssh.com",
            "sk-ssh-ed25519@openssh.com",
            "sk-ssh-ed25519-cert-v01@openssh.com"
        ),
        (
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "sk-ecdsa-sha2-nistp256@openssh.com",
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"
        ),
    ];

    [Fact]
    public void Keys_of_openssh_load_with_their_type_size_and_fingerprint()
    {
        foreach (OpenSshKey sample in OpenSshKey.All)
        {
            string[] words = sample.Line.Split(' ');
            SshPublicKey key = SshPublicKey.Parse(sample.Line);

            Assert.Equal(words[0], key.KeyType);
            Assert.Equal((words[0], sample.KeySize), (words[0], key.KeySize));
            Assert.Equal(sample.Fingerprint, key.Fingerprint);
            Assert.True(key.IsSupported, words[0]);
            Assert.Equal(sample.Blob, key.Blob.ToArray());
            Assert.Equal($"{words[0]} {words[1]}", key.ToString());
            Assert.Equal(key, SshPublicKey.FromBlob(sample.Blob));
        }
    }

    [Fact]
    public void An_rsa_key_signs_in_three_ways_the_strongest_first_and_any_other_key_in_one()
    {
        SshSignatureAlgorithm[] AlgorithmsOf(OpenSshKey sample) => [.. SshPublicKey.FromBlob(sample.Blob).SignatureAlgorithms];

        Assert.Equal([SshSignatureAlgorithm.Ed25519], AlgorithmsOf(OpenSshKey.Ed25519));
        Assert.Equal([SshSignatureAlgorithm.EcdsaNistP256], AlgorithmsOf(OpenSshKey.P256));
        Assert.Equal([SshSignatureAlgorithm.EcdsaNistP384], AlgorithmsOf(OpenSshKey.P384));
        Assert.Equal([SshSignatureAlgorithm.EcdsaNistP521], AlgorithmsOf(OpenSshKey.P521));
        Assert.Equal(
            [SshSignatureAlgorithm.RsaSha512, SshSignatureAlgorithm.RsaSha256, SshSignatureAlgorithm.RsaSha1],
            AlgorithmsOf(OpenSshKey.Rsa)
        );
        Assert.Equal([SshSignatureAlgorithm.SecurityKeyEd25519], AlgorithmsOf(OpenSshKey.SecurityKeyEd25519));
        Assert.Equal([SshSignatureAlgorithm.SecurityKeyEcdsaNistP256], AlgorithmsOf(OpenSshKey.SecurityKeyP256));
    }

    [Fact]
    public void Every_signature_algorithm_has_one_name_and_one_key_type()
    {
        Assert.Equal(Enum.GetValues<SshSignatureAlgorithm>(), Names.Select(row => row.Algorithm).ToArray());
        foreach ((SshSignatureAlgorithm algorithm, string name, string keyType) in Names)
        {
            Assert.Equal(name, SshSignatureAlgorithms.NameOf(algorithm));
            Assert.Equal(keyType, SshSignatureAlgorithms.KeyTypeOf(algorithm));
            Assert.True(SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm parsed), name);
            Assert.Equal(algorithm, parsed);
            Assert.True(SshSignatureAlgorithms.TryParse(name, out parsed, out bool isCertificate), name);
            Assert.Equal((name, algorithm, false), (name, parsed, isCertificate));
        }

        string[] unknown = ["ssh-dss", "SSH-RSA", "SSH-ED25519", "rsa-sha2-256 ", "rsa-sha2-256-cert-v01@openssh.com", ""];
        Assert.All(unknown, name => Assert.False(SshSignatureAlgorithms.TryParse(name, out _), name));

        const SshSignatureAlgorithm Undefined = (SshSignatureAlgorithm)99;
        Assert.Throws<ArgumentOutOfRangeException>(() => SshSignatureAlgorithms.NameOf(Undefined));
        Assert.Throws<ArgumentOutOfRangeException>(() => SshSignatureAlgorithms.KeyTypeOf(Undefined));
    }

    [Fact]
    public void Eight_algorithms_go_with_certificates_and_have_a_second_name_for_them()
    {
        Assert.Equal(Certificates.Select(row => row.Algorithm).ToArray(), SshSignatureAlgorithms.ForCertificates.ToArray());
        foreach ((SshSignatureAlgorithm algorithm, string name, string keyType, string type) in Certificates)
        {
            Assert.Equal(name, SshSignatureAlgorithms.CertificateNameOf(algorithm));
            Assert.Equal((algorithm, keyType), (algorithm, SshSignatureAlgorithms.KeyTypeOf(algorithm)));
            Assert.Equal(type, SshSignatureAlgorithms.CertificateTypeOf(keyType));
            Assert.True(SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm parsed, out bool isCertificate), name);
            Assert.Equal((name, algorithm, true), (name, parsed, isCertificate));

            // Where only the name of a signature is expected, that of a certificate is none.
            Assert.False(SshSignatureAlgorithms.TryParse(name, out _), name);
        }

        // The first is the type of an RSA certificate, which as an algorithm stands for a signature with SHA-1. The second comes
        // from a draft of the IETF, the third from agents that sign through a web browser, and the fourth from the certificates
        // before version 01.
        string[] unknown =
        [
            "ssh-rsa-cert-v01@openssh.com",
            "ssh-ed25519-cert",
            "webauthn-sk-ecdsa-sha2-nistp256@openssh.com",
            "ssh-ed25519-cert-v00@openssh.com",
            "ssh-ed25519-cert-v01",
            "ssh-ed25519-cert-v01@openssh.com ",
            "SSH-ED25519-CERT-V01@OPENSSH.COM",
            "ssh-ed25519-cert-v01@openssh.com-cert-v01@openssh.com",
            "sk-ssh-ed25519@openssh.com-cert-v01@openssh.com",
            "ssh-dss-cert-v01@openssh.com",
            "ssh-mldsa44-ed25519",
            "",
        ];
        foreach (string name in unknown)
        {
            Assert.False(SshSignatureAlgorithms.TryParse(name, out _, out bool isCertificate), name);
            Assert.False(isCertificate, name);
        }

        const SshSignatureAlgorithm Undefined = (SshSignatureAlgorithm)99;
        Assert.Throws<ArgumentOutOfRangeException>(() => SshSignatureAlgorithms.CertificateNameOf(Undefined));
        Assert.Throws<ArgumentOutOfRangeException>(() => SshSignatureAlgorithms.CertificateNameOf(SshSignatureAlgorithm.RsaSha1));
        string[] typesWithoutCertificates = ["rsa-sha2-512", "ssh-ed25519-cert-v01@openssh.com", "ssh-mldsa44-ed25519", ""];
        Assert.All(
            typesWithoutCertificates,
            type => Assert.Throws<ArgumentOutOfRangeException>(() => SshSignatureAlgorithms.CertificateTypeOf(type))
        );
    }

    // One of them holds nothing behind its type, one breaks off there, and one has the name of an algorithm that is no key
    // type. The last is the beginning of a certificate, which is no key: SshCertificate reads it.
    [Fact]
    public void A_key_of_an_unknown_type_is_kept_as_it_came()
    {
        byte[][] blobs =
        [
            KeyWire.Text("x"),
            [.. KeyWire.Text("ssh-dss"), 0, 0, 0],
            [.. KeyWire.Text("rsa-sha2-512"), .. OpenSshKey.Rsa.Blob[11..]],
            [.. KeyWire.Text("ssh-mldsa44-ed25519"), .. KeyWire.Field(new byte[1344])],
            [
                .. KeyWire.Text("ssh-ed25519-cert-v01@openssh.com"),
                .. KeyWire.Field(new byte[32]),
                .. OpenSshKey.Ed25519.Blob[15..],
            ],
        ];
        foreach (byte[] blob in blobs)
        {
            SshPublicKey key = SshPublicKey.FromBlob(blob);

            Assert.False(key.IsSupported, key.KeyType);
            Assert.Equal(0, key.KeySize);
            Assert.Empty(key.SignatureAlgorithms);
            Assert.Equal(blob, key.Blob.ToArray());
            Assert.Equal(key, SshPublicKey.Parse($"{key} of a stranger"));
        }
    }

    [Fact]
    public void A_key_type_is_short_printable_and_free_of_commas_and_spaces()
    {
        string[] allowed = ["x", "!\"#$%&'()*+-./:;<=>?@[\\]^_`{|}~", new('a', 64)];
        string[] refused =
        [
            "",
            new('a', 65),
            "a,b",
            "a b",
            " a",
            "a\t",
            "a\n",
            "a\0",
            "\u001b[31m",
            "a\u007f",
            "a\u0080",
            "\u00ff",
        ];

        Assert.All(allowed, type => Assert.Equal(type, SshPublicKey.FromBlob(KeyWire.Text(type)).KeyType));
        Assert.All(refused, type => AssertRefused(KeyWire.Text(type), SshKeyError.Malformed));
    }

    [Fact]
    public void Anything_but_the_one_encoding_of_a_key_is_refused()
    {
        BigInteger e = 65_537;
        BigInteger n = OddOf(2048);
        byte[] ed25519 = OpenSshKey.Ed25519.Blob[^32..];
        byte[] p256 = OpenSshKey.P256.Blob[^65..];
        byte[] p384 = OpenSshKey.P384.Blob[^97..];
        byte evenOrOdd = (byte)(p256[^1] & 1);
        byte[] skEd25519 = KeyWire.Text("sk-ssh-ed25519@openssh.com");
        byte[] skP256 = KeyWire.Text("sk-ecdsa-sha2-nistp256@openssh.com");
        byte[] application = KeyWire.Text("ssh:");
        (string Name, byte[] Blob)[] malformed =
        [
            ("nothing", []),
            ("a length and no type", [0, 0, 0, 11]),
            ("a type longer than the blob", [0xFF, 0xFF, 0xFF, 0xFF, (byte)'x']),
            ("ed25519: 31 bytes", [.. KeyWire.Text("ssh-ed25519"), .. KeyWire.Field(ed25519.AsSpan(1))]),
            ("ed25519: 33 bytes", [.. KeyWire.Text("ssh-ed25519"), .. KeyWire.Field([.. ed25519, 0])]),
            ("ed25519: a second field", [.. OpenSshKey.Ed25519.Blob, .. KeyWire.Text("")]),
            ("p256: the point of another curve", Ecdsa("nistp256", "nistp256", p384)),
            ("p256: another curve", Ecdsa("nistp256", "nistp384", p384)),
            ("p256: another curve's name", Ecdsa("nistp256", "nistp384", p256)),
            ("p256: no curve's name", Ecdsa("nistp256", "", p256)),
            ("p256: a name in capitals", Ecdsa("nistp256", "NISTP256", p256)),
            ("p256: a compressed point", Ecdsa("nistp256", "nistp256", [(byte)(2 + evenOrOdd), .. p256[1..33]])),
            ("p256: a hybrid point", Ecdsa("nistp256", "nistp256", [(byte)(6 + evenOrOdd), .. p256[1..]])),
            ("p256: the point at infinity", Ecdsa("nistp256", "nistp256", [0])),
            ("p256: no point", Ecdsa("nistp256", "nistp256", [])),
            ("p256: a point without its 04", Ecdsa("nistp256", "nistp256", p256[1..])),
            ("p256: a point with a zero byte before it", Ecdsa("nistp256", "nistp256", [0, .. p256])),
            ("sk-ed25519: 31 bytes", [.. skEd25519, .. KeyWire.Field(ed25519.AsSpan(1)), .. application]),
            ("sk-ed25519: 33 bytes", [.. skEd25519, .. KeyWire.Field([.. ed25519, 0]), .. application]),
            ("sk-ed25519: no application", [.. skEd25519, .. KeyWire.Field(ed25519)]),
            ("sk-ed25519: the application in front", [.. skEd25519, .. application, .. KeyWire.Field(ed25519)]),
            ("sk-ed25519: a second application", [.. skEd25519, .. KeyWire.Field(ed25519), .. application, .. application]),
            ("sk-p256: no curve", [.. skP256, .. KeyWire.Field(p256), .. application]),
            ("sk-p256: another curve", [.. skP256, .. KeyWire.Text("nistp384"), .. KeyWire.Field(p384), .. application]),
            (
                "sk-p256: the point of another curve",
                [.. skP256, .. KeyWire.Text("nistp256"), .. KeyWire.Field(p384), .. application]
            ),
            (
                "sk-p256: a compressed point",
                [
                    .. skP256,
                    .. KeyWire.Text("nistp256"),
                    .. KeyWire.Field([(byte)(2 + evenOrOdd), .. p256[1..33]]),
                    .. application,
                ]
            ),
            ("sk-p256: no application", [.. skP256, .. KeyWire.Text("nistp256"), .. KeyWire.Field(p256)]),
            (
                "sk-p256: a second application",
                [.. skP256, .. KeyWire.Text("nistp256"), .. KeyWire.Field(p256), .. application, .. application]
            ),
            ("rsa: an even modulus", KeyWire.Rsa(e, n - 1)),
            ("rsa: an even modulus of 1,023 bits", KeyWire.Rsa(e, OddOf(1023) - 1)),
            ("rsa: an exponent of 1 and 1,023 bits", KeyWire.Rsa(1, OddOf(1023))),
            ("rsa: a modulus of 0", KeyWire.Rsa(e, 0)),
            ("rsa: a negative modulus", KeyWire.Rsa(e, -n)),
            ("rsa: an exponent of 0", KeyWire.Rsa(0, n)),
            ("rsa: an exponent of 1", KeyWire.Rsa(1, n)),
            ("rsa: an exponent of 2", KeyWire.Rsa(2, n)),
            ("rsa: an exponent of 65,536", KeyWire.Rsa(65_536, n)),
            ("rsa: a negative exponent", KeyWire.Rsa(-3, n)),
            ("rsa: an exponent of 65 bits", KeyWire.Rsa(OddOf(65), n)),
            ("rsa: the modulus in front", KeyWire.Rsa(n, e)),
            ("rsa: a second modulus", [.. KeyWire.Rsa(e, n), .. KeyWire.Mpint(n)]),
        ];

        Assert.All(malformed, row => AssertRefused(row.Blob, SshKeyError.Malformed, row.Name));
        AssertRefused(KeyWire.Rsa(e, OddOf(16_385)), SshKeyError.TooLarge);
    }

    // Such a key is sound, so its owner has to make a longer one and need not look for the damage.
    [Theory]
    [InlineData(512)]
    [InlineData(768)]
    [InlineData(1023)]
    public void A_sound_rsa_key_that_is_too_short_says_so(int bits)
    {
        SshKeyException error = Assert.Throws<SshKeyException>(() => SshPublicKey.FromBlob(KeyWire.Rsa(65_537, OddOf(bits))));

        Assert.Equal(SshKeyError.TooSmall, error.Reason);
        Assert.Equal(bits, error.ShortRsaKeySize);
        Assert.Contains($"{bits} bits", error.Message, StringComparison.Ordinal);
        Assert.Contains("1024", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rsa_keys_at_the_bounds_are_taken()
    {
        (BigInteger Exponent, int Bits)[] taken = [(3, 1024), (3, 1025), (65_537, 2047), ((BigInteger.One << 64) - 1, 16_384)];
        foreach ((BigInteger exponent, int bits) in taken)
        {
            SshPublicKey key = SshPublicKey.FromBlob(KeyWire.Rsa(exponent, OddOf(bits)));

            Assert.True(key.IsSupported);
            Assert.Equal(bits, key.KeySize);
        }
    }

    // Other readers, OpenSSH's among them, pass over the zero byte and take each of these for the same key, whose signatures
    // hold under all of them. A known_hosts line that revokes the key names one blob, so none of the others may be a key.
    [Fact]
    public void A_revoked_rsa_key_does_not_come_back_with_a_zero_byte_before_a_number()
    {
        byte[] exponent = [1, 0, 1];
        byte[] modulus = OpenSshKey.Rsa.Blob[^257..];
        byte[] Written(byte[] first, byte[] second) =>
            [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(first), .. KeyWire.Field(second)];

        Assert.Equal(OpenSshKey.Rsa.Blob, Written(exponent, modulus));
        AssertRefused(Written([0, .. exponent], modulus), SshKeyError.Malformed);
        AssertRefused(Written(exponent, [0, .. modulus]), SshKeyError.Malformed);
        AssertRefused(Written([0, .. exponent], [0, .. modulus]), SshKeyError.Malformed);
    }

    [Fact]
    public void A_blob_that_ends_early_or_goes_on_is_refused()
    {
        foreach (OpenSshKey sample in OpenSshKey.All)
        {
            byte[] blob = sample.Blob;
            for (int length = 0; length < blob.Length; length++)
            {
                AssertRefused(blob[..length], SshKeyError.Malformed);
            }

            AssertRefused([.. blob, 0], SshKeyError.Malformed);
        }
    }

    [Fact]
    public void Keys_are_equal_when_their_blobs_are()
    {
        byte[] blob = OpenSshKey.Ed25519.Blob;
        SshPublicKey key = SshPublicKey.FromBlob(blob);
        SshPublicKey same = SshPublicKey.Parse(OpenSshKey.Ed25519.Line);
        blob[^1] ^= 1;
        SshPublicKey other = SshPublicKey.FromBlob(blob);

        // The array it was read from has changed since, and the key has not.
        Assert.Equal(OpenSshKey.Ed25519.Blob, key.Blob.ToArray());
        Assert.True(key.Equals(same));
        Assert.True(key.Equals((object)same));
        Assert.Equal(key.GetHashCode(), same.GetHashCode());
        Assert.False(key.Equals(other));
        Assert.NotEqual(key.Fingerprint, other.Fingerprint);
        Assert.False(key.Equals(null));
        Assert.False(key.Equals((object)key.ToString()));

        // The operators say what Equals does, and not whether both are one object.
        SshPublicKey? none = null;
        Assert.True(key == same);
        Assert.False(key != same);
        Assert.False(key == other);
        Assert.True(key != other);
        Assert.False(key == none);
        Assert.False(none == key);
        Assert.True(none != key);
        Assert.True(none == null);
        Assert.False(none != null);
    }

    [Fact]
    public void A_line_is_a_type_a_blob_and_perhaps_a_comment()
    {
        SshPublicKey expected = SshPublicKey.FromBlob(OpenSshKey.Ed25519.Blob);
        string blob = Convert.ToBase64String(OpenSshKey.Ed25519.Blob);
        string[] lines =
        [
            $"ssh-ed25519 {blob}",
            $"ssh-ed25519 {blob} a comment, with words",
            $"ssh-ed25519\t{blob}\ta comment",
            $"ssh-ed25519   \t {blob}   ",
            $"  ssh-ed25519 {blob}\n",
            $"\tssh-ed25519 {blob} a comment\r\n",
        ];

        foreach (string line in lines)
        {
            Assert.Equal(expected, SshPublicKey.Parse(line));
            Assert.True(SshPublicKey.TryParse(line, out SshPublicKey? key), line);
            Assert.Equal(expected, key);
        }
    }

    [Fact]
    public void Text_that_is_no_key_line_is_refused()
    {
        string blob = Convert.ToBase64String(OpenSshKey.Ed25519.Blob);
        string rsa = Convert.ToBase64String(OpenSshKey.Rsa.Blob);
        string[] lines =
        [
            "",
            " \t\r\n",
            "ssh-ed25519",
            "ssh-ed25519 ",
            blob,
            $"{blob} ssh-ed25519",
            $"example.org ssh-ed25519 {blob}",
            $"ssh-ed25519 {blob}\nssh-ed25519 {blob}",
            $"ssh-ed25519 {blob} a\rb",
            $"ssh-ed25519\n{blob}",
            $"ssh-rsa {blob}",
            $"ssh-ed25519 {rsa}",
            $"SSH-ED25519 {blob}",
            $"ssh-ed2551\u2079 {blob}",
            $"ssh-ed25519 {blob[..^1]}",
            $"ssh-ed25519 {blob[..^4]}",
            $"ssh-ed25519 {blob[..^4]}====",
            $"ssh-ed25519 {blob[..8]}*{blob[9..]}",
            $"ssh-ed25519 {blob[..8]}\u00a0{blob[8..]}",
            "ssh-ed25519 AAAA",
            "ssh-ed25519 =",
            "ssh-rsa-something AAAAB3NzaC1yc2E=",
        ];

        foreach (string line in lines)
        {
            Assert.Equal(
                (line, SshKeyError.Malformed),
                (line, Assert.Throws<SshKeyException>(() => SshPublicKey.Parse(line)).Reason)
            );
            Assert.False(SshPublicKey.TryParse(line, out SshPublicKey? key), line);
            Assert.Null(key);
        }

        string tooLarge = $"ssh-rsa {Convert.ToBase64String(KeyWire.Rsa(65_537, OddOf(16_385)))}";
        Assert.Equal(SshKeyError.TooLarge, Assert.Throws<SshKeyException>(() => SshPublicKey.Parse(tooLarge)).Reason);
        Assert.False(SshPublicKey.TryParse(tooLarge, out _));
        Assert.Throws<ArgumentNullException>(() => SshPublicKey.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => SshPublicKey.TryParse(null!, out _));
    }

    [Fact]
    public void The_three_curves_have_their_length_hash_and_points()
    {
        (string Name, int KeySize, int FieldSize, HashAlgorithmName Hash, string Oid)[] rows =
        [
            ("nistp256", 256, 32, HashAlgorithmName.SHA256, "1.2.840.10045.3.1.7"),
            ("nistp384", 384, 48, HashAlgorithmName.SHA384, "1.3.132.0.34"),
            ("nistp521", 521, 66, HashAlgorithmName.SHA512, "1.3.132.0.35"),
        ];
        foreach ((string name, int keySize, int fieldSize, HashAlgorithmName hash, string oid) in rows)
        {
            Assert.True(SshCurve.TryGet(name, out SshCurve? curve), name);
            Assert.Equal((name, keySize, fieldSize, hash), (curve.Name, curve.KeySize, curve.FieldSize, curve.Hash));
            Assert.Equal(oid, curve.Curve.Oid.Value);

            using ECDsa key = ECDsa.Create(curve.Curve);
            ECPoint point = key.ExportParameters(includePrivateParameters: false).Q;
            byte[] encoded = SshCurve.WritePoint(point);
            Assert.Equal([4, .. point.X!, .. point.Y!], encoded);
            Assert.Equal(1 + (2 * fieldSize), encoded.Length);
            Assert.True(curve.TryReadPoint(encoded, out ECPoint read), name);
            Assert.Equal(point.X, read.X);
            Assert.Equal(point.Y, read.Y);

            Assert.False(curve.TryReadPoint(encoded.AsSpan(1), out _), name);
            Assert.False(curve.TryReadPoint([.. encoded, 0], out _), name);
            Assert.False(curve.TryReadPoint([], out _), name);
            encoded[0] = 6;
            Assert.False(curve.TryReadPoint(encoded, out _), name);
        }

        Assert.False(SshCurve.TryGet("nistp224", out SshCurve? none));
        Assert.Null(none);
    }

    // An odd number of so many bits.
    private static BigInteger OddOf(int bits) => (BigInteger.One << (bits - 1)) + 1;

    private static byte[] Ecdsa(string typeCurve, string curve, byte[] point) =>
        [.. KeyWire.Text("ecdsa-sha2-" + typeCurve), .. KeyWire.Text(curve), .. KeyWire.Field(point)];

    private static void AssertRefused(byte[] blob, SshKeyError reason, string? name = null)
    {
        Exception? error = Record.Exception(() => SshPublicKey.FromBlob(blob));
        if (error is not SshKeyException refused || refused.Reason != reason)
        {
            Assert.Fail($"{name ?? Convert.ToHexString(blob)}: {error?.ToString() ?? "taken"}");
        }
    }
}

// A key that ssh-keygen of OpenSSH 10.6p2 made for these tests: the line of its .pub file, and the size and the fingerprint
// that `ssh-keygen -l` prints. The two that stand for security keys were written without a device, by the text of PROTOCOL.u2f,
// and ssh-keygen reads them. The private halves exist no more.
internal sealed record OpenSshKey(string Line, int KeySize, string Fingerprint)
{
    public static OpenSshKey Ed25519 { get; } =
        new(
            "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIG68KhVTJQsjTbxzE6pXYudokwwhLuYY3+6m22r4du5K ed25519 of a test",
            256,
            "SHA256:xE7UO+zswxUU/LtHfCeJsMdtm73aULi6AAyFDw0+2BQ"
        );

    public static OpenSshKey P256 { get; } =
        new(
            "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBABunMLj2pjS5Z+2YyQYgc/dPlsd"
                + "jbcD2aQajFTGtQ1rydwJHvSMqUVybDEYTUJx3a//+r8g+wz2QxzCCXfi0+M= p256 of a test",
            256,
            "SHA256:XbUEAiN1TBZCXUuRH6rlxHgHIJHh0aIMejuvmi7imzU"
        );

    public static OpenSshKey P384 { get; } =
        new(
            "ecdsa-sha2-nistp384 AAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAAAIbmlzdHAzODQAAABhBJIQxaorZhI8pU/yj3V6koYGcLw6"
                + "L3h4hNfWjcr6YTrbhI8D+fHRZGDRGZnIE1EK/VsHAoxNjce4ZN4U6HUEippNh0ost3t5hS6+CEFMTelj0FoqZoNCDlvT0SIBtiiy"
                + "rA== p384 of a test",
            384,
            "SHA256:JRmmvmNVCME5cWeBNgSc71bgLQmElWpPaDx/UD2GHNo"
        );

    public static OpenSshKey P521 { get; } =
        new(
            "ecdsa-sha2-nistp521 AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAAAIbmlzdHA1MjEAAACFBAHYwQ3A3IcuLVs5KkNe8rvWSWXb"
                + "vTakL2srZoeDWTx0GLNw4Z8KiyzXbM7pt2zt9mGc2f67N2s/9NZqKDpg2BSUhwHt7DvwO5quK04FsJEaXI5un3mqKjHj/w4JNhIR"
                + "1J2YkNzWNuYU6UQNIV3QAhxUU5fl+xHrLXVxlbFz+9g4LhL5WA== p521 of a test",
            521,
            "SHA256:cppf24dGDa08ArL1+R6tEUl8Rni6CHIlPXvBZMfrEiM"
        );

    public static OpenSshKey Rsa { get; } =
        new(
            "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAQC3f5CCBUbEBCQIThAHCeGqwfN8YNanuKCbBFGViuNfl8hPoXciV8in77is+SjO"
                + "W3JY0jI71HRDdv6LfW98VBdg6vjAfkWKAFCDDi727EFbP6gyULhsXcJzOyx9cd4S9GDJU7OWlQQ6ByAUrqYhmJamKsCNzvlhc/0p"
                + "YAWRo9g6yc6YsGhsvuGWu60YU+6qjdUYQTEN4t1rPSEwsYOV4HU+MtKwvM+Mx5Q41x/EFNkNQl87BmvMtbktL4CDcymoAIajD0dn"
                + "dqnRkJFZRWxd19toZe1q5L6uJJ9vRBS10XRWNPmfZuPDS7ngGKwXy9lxB4JP61i52y57YGmLO376jTCX rsa of a test",
            2048,
            "SHA256:rHlL90TbOw8yZEkf/GnWjthOZdWU3cgX7H/e6g+GZNE"
        );

    public static OpenSshKey SmallRsa { get; } =
        new(
            "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAAAgQCoj6qM1mp6jnp2N4y2Hzpo0ynZbJtsrbw9Obt1pddU0n2y8vjoZDN8WNRPtbL4"
                + "47vTDRI+Wya7wSFBlhQtEUNhSwaQr5BRxhRbWiqUYAurooH7oIOyDHc9L00/cOASPUzmvYE9fn4eUl/fxbdbsjtcZw1BYYiht8Kg"
                + "uNVDfjLUHw== rsa1024 of a test",
            1024,
            "SHA256:dcid1UgPpt52s+g7fphFHpcJ7yUL1zF5LRS3NlCUPMU"
        );

    public static OpenSshKey SecurityKeyEd25519 { get; } =
        new(
            "sk-ssh-ed25519@openssh.com AAAAGnNrLXNzaC1lZDI1NTE5QG9wZW5zc2guY29tAAAAIFg6dePlje0q2nz2YPFU72fMPB/wPPSM27fZ"
                + "zlg4yJlqAAAABHNzaDo= sk-ed25519 of a test",
            256,
            "SHA256:QnToAYiIFtlqizjz7iyT5fPJlpMu1aSb0LkAA5YYWH8"
        );

    public static OpenSshKey SecurityKeyP256 { get; } =
        new(
            "sk-ecdsa-sha2-nistp256@openssh.com AAAAInNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20AAAAIbmlzdHAyNTYAAABB"
                + "BLDpw/N+Oz7mmCLyC3GzwkIc9+Yon8etNUtnAVYOilCxZFMBp94tHa5AngkTPrdKnjw2krxULOBGirjDYBz2J20AAAAEc3NoOg== sk-p256 "
                + "of a test",
            256,
            "SHA256:k4uC0DYOgZE2nz8AIpIkDhGkhaFvewd3R3uHzfmFQMk"
        );

    public static OpenSshKey[] All => [Ed25519, P256, P384, P521, Rsa, SmallRsa, SecurityKeyEd25519, SecurityKeyP256];

    // A new array each time.
    public byte[] Blob => Convert.FromBase64String(Line.Split(' ')[1]);
}

// The encodings of RFC 4251 section 5, written for these tests and apart from the module's own.
internal static class KeyWire
{
    public static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    // A character is one byte, so that a name can hold any.
    public static byte[] Text(string value) => Field(Encoding.Latin1.GetBytes(value));

    // Two's complement in as few bytes as hold the sign, and nothing for 0.
    public static byte[] Mpint(BigInteger value) => Field(value.IsZero ? [] : value.ToByteArray(isBigEndian: true));

    public static byte[] Rsa(BigInteger exponent, BigInteger modulus) =>
        [.. Text("ssh-rsa"), .. Mpint(exponent), .. Mpint(modulus)];

    private static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
