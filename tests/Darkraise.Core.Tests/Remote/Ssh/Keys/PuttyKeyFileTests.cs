using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// The format of appendix C of PuTTY's manual. PuTTYgen wrote the recorded files (tests/assets/verification/remote-vectors), so
// they prove the format. What they do not have, Parts writes from the text of that appendix: it shares only the kernel of Argon2
// with the reader, which has tests of its own. The keys in its files are those of OpenSshKeyFileTests and the first of RFC 8032.
public sealed class PuttyKeyFileTests
{
    private const string Passphrase = "correct horse";

    // RFC 8032 section 7.1, test 1.
    private static readonly byte[] RfcSeed = Convert.FromHexString(
        "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60"
    );

    private static readonly byte[] RfcPublicKey = Convert.FromHexString(
        "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a"
    );

    public static TheoryData<string> KeyNames => ["ed25519", "nistp256", "nistp384", "nistp521", "rsa"];

    [Theory]
    [InlineData("Key.PuTTY2.Ed25519.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY2.RSA.ppk", "ssh-rsa")]
    [InlineData("Key.PuTTY3.ECDSA.LeadingZero.ppk", "ecdsa-sha2-nistp256")]
    [InlineData("Key.PuTTY3.ECDSA.ppk", "ecdsa-sha2-nistp256")]
    [InlineData("Key.PuTTY3.Ed25519.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY3.RSA.ppk", "ssh-rsa")]
    public void A_file_of_PuTTYgen_that_is_not_encrypted_is_read(string name, string keyType)
    {
        byte[] file = Recorded(name);
        Assert.False(PuttyKeyFile.IsEncrypted(file));
        AssertRecordedKey(file, null, keyType);
    }

    // Each of these asks for 8 MiB and up to 21 passes, so each is opened only once.
    [Theory]
    [InlineData("Key.PuTTY2.Ed25519.Encrypted.12345.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY2.RSA.Encrypted.12345.ppk", "ssh-rsa")]
    [InlineData("Key.PuTTY3.ECDSA.Encrypted.Argon2id.12345.ppk", "ecdsa-sha2-nistp256")]
    [InlineData("Key.PuTTY3.Ed25519.Encrypted.Argon2d.12345.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY3.Ed25519.Encrypted.Argon2i.12345.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY3.Ed25519.Encrypted.Argon2id.12345.ppk", "ssh-ed25519")]
    [InlineData("Key.PuTTY3.RSA.Encrypted.Argon2id.12345.ppk", "ssh-rsa")]
    public void A_file_of_PuTTYgen_that_is_encrypted_opens_with_its_passphrase(string name, string keyType)
    {
        byte[] file = Recorded(name);
        Assert.True(PuttyKeyFile.IsEncrypted(file));
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(file).Reason);
        using RemoteSecret passphrase = RemoteSecret.FromText("12345");
        AssertRecordedKey(file, passphrase, keyType);
    }

    [Theory]
    [MemberData(nameof(KeyNames))]
    public void A_key_of_each_type_is_read_from_both_versions(string name)
    {
        Parts parts = PartsOf(name);
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using RemoteSecret wrong = RemoteSecret.FromText("correct horsE");
        using RemoteSecret empty = new([]);
        foreach (int version in new[] { 2, 3 })
        {
            byte[] plain = (parts with { Version = version }).Write();
            Assert.False(PuttyKeyFile.IsEncrypted(plain));
            AssertKey(plain, null, parts);
            AssertKey(plain, passphrase, parts);

            byte[] encrypted = (parts with { Version = version, Passphrase = Bytes(Passphrase) }).Write();
            Assert.True(PuttyKeyFile.IsEncrypted(encrypted));
            AssertKey(encrypted, passphrase, parts);
            Assert.Equal(SshKeyError.WrongPassphrase, Refusal(encrypted, wrong).Reason);
            Assert.Equal(SshKeyError.WrongPassphrase, Refusal(encrypted, empty).Reason);
            Assert.Equal(SshKeyError.PassphraseRequired, Refusal(encrypted).Reason);
        }
    }

    [Theory]
    [InlineData("Argon2id")]
    [InlineData("Argon2i")]
    [InlineData("Argon2d")]
    public void Each_number_of_the_derivation_goes_where_Argon2_takes_it(string derivation)
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (
            (int memory, int passes, int parallelism, int saltSize) in new[] { (8, 1, 1, 8), (17, 3, 2, 64), (40, 2, 5, 16) }
        )
        {
            Parts parts = new()
            {
                Passphrase = Bytes(Passphrase),
                Derivation = derivation,
                Memory = memory,
                Passes = passes,
                Parallelism = parallelism,
                Salt = [.. Enumerable.Range(0xA0, saltSize).Select(i => (byte)i)],
            };
            AssertKey(parts.Write(), passphrase, parts);
        }
    }

    // PuTTY up to 0.74 wrote a seed without the zero bytes at its end. The seeds here count 1, 2, 3 and so on and end in one and
    // in two zero bytes; their public keys were worked out with the formulas of RFC 8032 in Python.
    [Theory]
    [InlineData(31, "d72dc667a60c6059b5c3a79a90991af252215dbf201061762d10771393e7d651")]
    [InlineData(30, "b5bb2ed9203dd6c98f17fc6d6bd1a39f57a7c1cc3ea37ace940b766bae78c904")]
    public void A_seed_is_filled_up_with_the_zero_bytes_at_its_end(int length, string publicKey)
    {
        byte[] seed = new byte[32];
        for (int i = 0; i < length; i++)
        {
            seed[i] = (byte)(i + 1);
        }

        Parts parts = new() { PublicBlob = Blob(Convert.FromHexString(publicKey)) };
        for (int stored = length; stored <= seed.Length; stored++)
        {
            AssertKey((parts with { PrivatePart = KeyWire.Field(seed.AsSpan(..stored)) }).Write(), null, parts);
        }

        byte[] shorter = (parts with { PrivatePart = KeyWire.Field(seed.AsSpan(..(length - 1))) }).Write();
        Assert.Equal(SshKeyError.Malformed, Refusal(shorter).Reason);
        byte[] longer = (parts with { PrivatePart = KeyWire.Field([.. seed, 0]) }).Write();
        Assert.Equal(SshKeyError.Malformed, Refusal(longer).Reason);
    }

    // PuTTYgen puts a certificate in the place of the public half.
    [Theory]
    [MemberData(nameof(KeyNames))]
    public void A_stored_certificate_comes_with_its_key(string name)
    {
        Parts parts = PartsOf(name);
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        byte[] certificate = new CertificateBuilder(SshPublicKey.FromBlob(parts.PublicBlob), authority).Blob();
        Parts certified = parts with { Algorithm = CertificateType(parts.Algorithm), PublicBlob = certificate };
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (int version in new[] { 2, 3 })
        {
            byte[] file = (certified with { Version = version, Passphrase = Bytes(Passphrase) }).Write();
            Assert.True(PuttyKeyFile.IsEncrypted(file));
            Assert.Equal(parts.PublicBlob, PuttyKeyFile.ReadPublicHalf(file, RemoteLimits.Default)?.Blob.ToArray());
            Assert.Equal(certificate, PuttyKeyFile.ReadCertificate(file, RemoteLimits.Default)?.Blob.ToArray());
            Assert.Equal(certificate, SshPrivateKey.ReadCertificate(file, RemoteLimits.Default)?.Blob.ToArray());

            using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase);
            Assert.Equal(parts.PublicBlob, key.PublicKey.Blob.ToArray());
            Assert.Equal(certificate, Assert.Single(key.Certificates).Blob.ToArray());
            Assert.Null(key.CertificateFailure);
            OpenSshKeyFileTests.AssertSigns(key, parts.PublicLine);
        }
    }

    // Nobody logs in with one, and the key is still good.
    [Fact]
    public void A_stored_certificate_of_a_host_is_left_out()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        byte[] file = Certified(new CertificateBuilder(SshPublicKey.FromBlob(Blob(RfcPublicKey)), authority) { Role = 2 });
        using SshPrivateKey key = SshPrivateKey.Parse(file);
        Assert.Equal(Blob(RfcPublicKey), key.PublicKey.Blob.ToArray());
        Assert.Empty(key.Certificates);
        SshKeyException failure = Assert.IsType<SshKeyException>(key.CertificateFailure);
        Assert.Equal(SshKeyError.Malformed, failure.Reason);
        Assert.Contains("host", failure.Message, StringComparison.Ordinal);

        // Who reads the certificate without the key looks at its role.
        Assert.Equal(SshCertificateRole.Host, SshPrivateKey.ReadCertificate(file, RemoteLimits.Default)?.Role);
    }

    // Without its certificate the file has no public half. The files are encrypted, so each is refused before a passphrase is
    // asked for.
    [Fact]
    public void A_stored_certificate_that_does_not_load_spoils_the_file()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        SshPublicKey certified = SshPublicKey.FromBlob(Blob(RfcPublicKey));
        byte[] good = new CertificateBuilder(certified, authority).Blob();
        byte[] unsigned = [.. good];
        unsigned[^1] ^= 1;
        Parts parts = new()
        {
            Algorithm = "ssh-ed25519-cert-v01@openssh.com",
            PublicBlob = good,
            Passphrase = Bytes(Passphrase),
        };
        (string Fault, Parts File)[] rows =
        [
            ("a signature that does not hold", parts with { PublicBlob = unsigned }),
            ("a certificate that ends early", parts with { PublicBlob = good[..^1] }),
            ("a certificate that goes on", parts with { PublicBlob = [.. good, 0] }),
            ("the type of another certificate", parts with { Algorithm = "ssh-rsa-cert-v01@openssh.com" }),
            ("the type of a plain key", parts with { Algorithm = "ssh-ed25519" }),
            ("a plain key", parts with { PublicBlob = Blob(RfcPublicKey) }),
            ("nothing", parts with { PublicBlob = [] }),
        ];
        List<string> wrong = [];
        foreach ((string fault, Parts file) in rows)
        {
            byte[] written = file.Write();
            Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(written).Dispose());
            if (thrown is not SshKeyException { Reason: SshKeyError.Malformed })
            {
                wrong.Add($"{fault}: {thrown?.ToString() ?? "it was read"}");
            }

            if (
                PuttyKeyFile.ReadCertificate(written, RemoteLimits.Default) is not null
                || PuttyKeyFile.ReadPublicHalf(written, RemoteLimits.Default) is not null
            )
            {
                wrong.Add($"{fault}: its public half or its certificate is shown");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(parts.Write()).Reason);
    }

    // The same reason as for one in a file beside the key. The file is encrypted, and nobody is asked for its passphrase first.
    [Fact]
    public void A_stored_certificate_past_a_limit_is_too_large()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        var builder = new CertificateBuilder(SshPublicKey.FromBlob(Blob(RfcPublicKey)), authority)
        {
            Principals = ["a", "b", "c"],
        };
        byte[] file = new Parts
        {
            Algorithm = "ssh-ed25519-cert-v01@openssh.com",
            PublicBlob = builder.Blob(),
            Passphrase = Bytes(Passphrase),
        }.Write();

        var two = new RemoteLimits { MaxCertificateEntries = 2 };
        SshKeyException error = Refusal(file, limits: two);
        Assert.Equal(SshKeyError.TooLarge, error.Reason);
        Assert.Contains(nameof(RemoteLimits.MaxCertificateEntries), error.Message, StringComparison.Ordinal);
        Assert.Null(PuttyKeyFile.ReadCertificate(file, two));
        Assert.Null(PuttyKeyFile.ReadPublicHalf(file, two));

        var three = new RemoteLimits { MaxCertificateEntries = 3 };
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(file, limits: three).Reason);
    }

    [Fact]
    public void A_stored_certificate_of_a_short_authority_is_too_small()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        byte[] tooShort = KeyWire.Rsa(65_537, (System.Numerics.BigInteger.One << 767) + 1);
        byte[] file = Certified(
            new CertificateBuilder(SshPublicKey.FromBlob(Blob(RfcPublicKey)), authority)
            {
                Field = (name, value) => name == "authority key" ? tooShort : value,
            }
        );

        Assert.Equal(SshKeyError.TooSmall, Refusal(file).Reason);
    }

    // Verifying one takes a while when its authority has a large RSA key. The buffer that the public lines are decoded into is
    // made each time that they are read.
    [Fact]
    public void A_stored_certificate_is_read_once()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        byte[] certificate = new CertificateBuilder(SshPublicKey.FromBlob(Blob(RfcPublicKey)), authority).Blob();
        byte[] file = new Parts { Algorithm = "ssh-ed25519-cert-v01@openssh.com", PublicBlob = certificate }.Write();
        int decoded = (certificate.Length + 47) / 48 * 48;
        List<byte[]> buffers = [];
        SecretBuffer.CreatedForTests = buffers.Add;
        try
        {
            using SshPrivateKey key = SshPrivateKey.Parse(file);
            Assert.Single(key.Certificates);
        }
        finally
        {
            SecretBuffer.CreatedForTests = null;
        }

        Assert.Single(buffers, buffer => buffer.Length == decoded);
    }

    // Only an agent signs with such a key, and PuTTYgen puts none into a file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stored_certificate_over_a_security_key_is_unsupported(bool isEncrypted)
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        foreach (OpenSshKey sample in new[] { OpenSshKey.SecurityKeyEd25519, OpenSshKey.SecurityKeyP256 })
        {
            string[] words = new CertificateBuilder(SshPublicKey.Parse(sample.Line), authority).Line().Split(' ');
            Parts parts = Of(string.Join(' ', words)) with { Passphrase = isEncrypted ? Bytes(Passphrase) : null };
            SshKeyException error = Refusal(parts.Write());
            Assert.Equal((words[0], SshKeyError.Unsupported), (words[0], error.Reason));
            Assert.Contains(words[0], error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_stored_certificate_over_another_key_is_refused_with_its_file()
    {
        using SshPrivateKey authority = SshPrivateKey.FromEd25519(RfcSeed, "");
        byte[] other = [.. RfcPublicKey];
        other[0] ^= 1;
        byte[] file = Certified(new CertificateBuilder(SshPublicKey.FromBlob(Blob(other)), authority));
        Assert.Equal(SshKeyError.Malformed, Refusal(file).Reason);
    }

    // No row gives a passphrase, and those of an encrypted file say what is wrong with it all the same: nobody is asked for a
    // passphrase that opens nothing.
    [Fact]
    public void A_file_that_the_format_does_not_allow_is_refused()
    {
        string plain2 = Text(new Parts { Version = 2 });
        string plain3 = Text(new Parts());
        string locked2 = Text(new Parts { Version = 2, Passphrase = Bytes(Passphrase) });
        string locked3 = Text(new Parts { Passphrase = Bytes(Passphrase) });
        const SshKeyError Malformed = SshKeyError.Malformed;
        const SshKeyError Unsupported = SshKeyError.Unsupported;
        string publicLine = Convert.ToBase64String(Blob(RfcPublicKey))[..64];
        string salt = "Argon2-Salt: 000102030405060708090A0B0C0D0E0F";
        string fortyNineMore = Convert.ToHexString(new byte[49]);
        (string Fault, string File, SshKeyError Reason, string[] Says)[] rows =
        [
            ("version 1", Change(plain2, "File-2", "File-1"), Unsupported, [": 1.", "0.52", "PuTTYgen"]),
            ("version 4", Change(plain3, "File-3", "File-4"), Unsupported, [": 4.", "PuTTYgen", "version 3"]),
            ("version 30", Change(plain3, "File-3", "File-30"), Unsupported, [": 30."]),
            ("version 0", Change(plain3, "File-3", "File-0"), Malformed, []),
            ("version 03", Change(plain3, "File-3", "File-03"), Malformed, []),
            ("no version", Change(plain3, "File-3", "File-"), Malformed, []),
            ("a version that is no number", Change(plain3, "File-3", "File-3a"), Malformed, []),
            ("a negative version", Change(plain3, "File-3", "File--3"), Malformed, []),
            ("no space behind the version", Change(plain3, "File-3: ", "File-3:"), Malformed, []),
            ("a DSA key by its first line", Change(plain3, ": ssh-ed25519", ": ssh-dss"), Unsupported, ["ssh-dss", "PuTTYgen"]),
            ("a DSA key throughout", Text(OfType("ssh-dss")), Unsupported, ["ssh-dss", "PuTTYgen"]),
            ("an Ed448 key", Text(OfType("ssh-ed448")), Unsupported, ["ssh-ed448"]),
            ("a security key", Text(OfType("sk-ssh-ed25519@openssh.com")), Unsupported, ["sk-ssh-ed25519@openssh.com"]),
            ("a DSA certificate", Text(OfType("ssh-dss-cert-v01@openssh.com")), Unsupported, ["ssh-dss-cert-v01@openssh.com"]),
            ("the name of a signature", Text(OfType("rsa-sha2-512")), Unsupported, ["rsa-sha2-512"]),
            ("a space behind the algorithm", Change(plain3, ": ssh-ed25519", ": ssh-ed25519 "), Unsupported, []),
            ("another encryption", Change(locked3, "aes256-cbc", "aes256-gcm"), Unsupported, ["aes256-gcm", "aes256-cbc"]),
            ("an encryption in capitals", Change(locked2, "aes256-cbc", "AES256-CBC"), Unsupported, ["AES256-CBC"]),
            ("no name of an encryption", Change(plain3, "none", ""), Unsupported, []),
            ("no line Encryption", Change(plain3, "Encryption: none\n", ""), Malformed, ["Encryption"]),
            ("no line Comment", Change(plain3, "Comment: made by a test\n", ""), Malformed, ["Comment"]),
            ("two lines Comment", Change(plain3, "Comment: ", "Comment: \nComment: "), Malformed, ["Public-Lines"]),
            (
                "two lines in the other order",
                Change(plain3, "Encryption: none\nComment: made by a test", "Comment: \nEncryption: none"),
                Malformed,
                ["Encryption"]
            ),
            ("a name in small letters", Change(plain3, "Comment", "comment"), Malformed, ["Comment"]),
            ("no space behind a name", Change(plain3, "Encryption: ", "Encryption:"), Malformed, ["Encryption"]),
            ("a space in front of a name", Change(plain3, "Encryption", " Encryption"), Malformed, ["Encryption"]),
            ("an empty line", Change(plain3, "Private-Lines", "\nPrivate-Lines"), Malformed, ["Private-Lines"]),
            ("a line too many", Change(plain3, "Public-Lines: 2", "Public-Lines: 3"), Malformed, ["Public-Lines"]),
            ("a line too few", Change(plain3, "Public-Lines: 2", "Public-Lines: 1"), Malformed, []),
            ("no line of the public half", Change(plain3, "Public-Lines: 2", "Public-Lines: 0"), Malformed, []),
            (
                "more lines than the file has",
                Change(plain3, "Private-Lines: 1", "Private-Lines: 4294967295"),
                Malformed,
                ["Private-Lines"]
            ),
            ("a count of 33 bits", Change(plain3, "Public-Lines: 2", "Public-Lines: 4294967298"), Malformed, ["Public-Lines"]),
            ("a negative count", Change(plain3, "Public-Lines: 2", "Public-Lines: -2"), Malformed, ["Public-Lines"]),
            ("a count with its sign", Change(plain3, "Public-Lines: 2", "Public-Lines: +2"), Malformed, ["Public-Lines"]),
            ("a count behind two spaces", Change(plain3, "Public-Lines: 2", "Public-Lines:  2"), Malformed, ["Public-Lines"]),
            ("a count with a NUL", Change(plain3, "Public-Lines: 2", "Public-Lines: 2\0"), Malformed, ["Public-Lines"]),
            ("no count", Change(plain3, "Public-Lines: 2", "Public-Lines: "), Malformed, ["Public-Lines"]),
            (
                "a line of 68 characters",
                Change(Change(plain3, publicLine + "\n", publicLine), "Public-Lines: 2", "Public-Lines: 1"),
                Malformed,
                ["Public-Lines"]
            ),
            ("a line of base64 that is cut", Change(plain3, publicLine, publicLine[..63]), Malformed, ["Public-Lines"]),
            (
                "a line with a space",
                Change(plain3, publicLine, publicLine[..32] + " " + publicLine[33..]),
                Malformed,
                ["Public-Lines"]
            ),
            ("a line of spaces", Change(plain3, "Private-Lines: 1", "Private-Lines: 2\n    "), Malformed, ["Private-Lines"]),
            ("a character of the other base64", Change(plain3, publicLine, "-" + publicLine[1..]), Malformed, ["Public-Lines"]),
            ("a MAC of 38 digits", Text(new Parts { Version = 2, Mac = new byte[19] }), Malformed, ["Private-MAC"]),
            ("a MAC of 42 digits", Text(new Parts { Version = 2, Mac = new byte[21] }), Malformed, ["Private-MAC"]),
            ("a MAC of version 2 in version 3", Text(new Parts { Mac = new byte[20] }), Malformed, ["Private-MAC"]),
            ("a MAC of 66 digits", Text(new Parts { Mac = new byte[33] }), Malformed, ["Private-MAC"]),
            ("a MAC with half a byte more", plain3.TrimEnd('\n') + "0", Malformed, ["Private-MAC"]),
            ("a MAC that is not hexadecimal", plain3.TrimEnd('\n')[..^1] + "g", Malformed, ["Private-MAC"]),
            ("no MAC", Change(plain3, "Private-MAC", "Private-Hash"), Malformed, ["Private-MAC"]),
            (
                "a derivation in version 2",
                Change(locked2, "Private-Lines", "Key-Derivation: Argon2id\nPrivate-Lines"),
                Malformed,
                ["Private-Lines"]
            ),
            (
                "a derivation without an encryption",
                Change(plain3, "Private-Lines", "Key-Derivation: Argon2id\nPrivate-Lines"),
                Malformed,
                ["Private-Lines"]
            ),
            ("no derivation", Change(locked3, "Key-Derivation: Argon2id\n", ""), Malformed, ["Key-Derivation"]),
            ("another derivation", Change(locked3, "Argon2id", "scrypt"), Malformed, ["Key-Derivation"]),
            ("a derivation in small letters", Change(locked3, "Argon2id", "argon2id"), Malformed, ["Key-Derivation"]),
            ("no pass", Change(locked3, "Argon2-Passes: 1", "Argon2-Passes: 0"), Malformed, []),
            ("no lane", Change(locked3, "Argon2-Parallelism: 1", "Argon2-Parallelism: 0"), Malformed, []),
            ("7 KiB for a lane", Change(locked3, "Argon2-Memory: 8", "Argon2-Memory: 7"), Malformed, []),
            ("no memory", Change(locked3, "Argon2-Memory: 8", "Argon2-Memory: 0"), Malformed, []),
            ("8 KiB for two lanes", Change(locked3, "Argon2-Parallelism: 1", "Argon2-Parallelism: 2"), Malformed, []),
            (
                "more lanes than 32 bits of memory",
                Change(locked3, "Argon2-Parallelism: 1", "Argon2-Parallelism: 4294967295"),
                Malformed,
                []
            ),
            ("memory of 33 bits", Change(locked3, "Argon2-Memory: 8", "Argon2-Memory: 4294967304"), Malformed, ["Argon2-Memory"]),
            ("memory that is no number", Change(locked3, "Argon2-Memory: 8", "Argon2-Memory: 0x8"), Malformed, ["Argon2-Memory"]),
            ("a salt of 7 bytes", Change(locked3, salt, "Argon2-Salt: 00010203040506"), Malformed, []),
            ("no salt", Change(locked3, salt, "Argon2-Salt: "), Malformed, []),
            ("a salt of 65 bytes", Change(locked3, salt, salt + fortyNineMore), Malformed, ["Argon2-Salt"]),
            ("a salt with half a byte", Change(locked3, salt, salt + "0"), Malformed, ["Argon2-Salt"]),
            ("a salt that is not hexadecimal", Change(locked3, salt, salt[..^1] + "x"), Malformed, ["Argon2-Salt"]),
            ("half a block", Text(new Parts { Passphrase = Bytes(Passphrase), Stored = new byte[40] }), Malformed, []),
            ("no block", Text(new Parts { Passphrase = Bytes(Passphrase), Stored = [] }), Malformed, []),
            (
                "half a block in version 2",
                Text(
                    new Parts
                    {
                        Version = 2,
                        Passphrase = Bytes(Passphrase),
                        Stored = new byte[40],
                    }
                ),
                Malformed,
                []
            ),
        ];

        List<string> wrong = [];
        foreach ((string fault, string file, SshKeyError reason, string[] says) in rows)
        {
            Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(Bytes(file)).Dispose());
            if (
                thrown is not SshKeyException error
                || error.Reason != reason
                || !says.All(part => error.Message.Contains(part, StringComparison.Ordinal))
            )
            {
                wrong.Add($"{fault}: {thrown?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        AssertKey(Bytes(plain2), null, new Parts());
        AssertKey(Bytes(plain3), null, new Parts());
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(Bytes(locked2)).Reason);
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(Bytes(locked3)).Reason);
    }

    // Each of these files has as many lines as it says, and their bytes are those of the right key.
    [Fact]
    public void A_line_has_at_most_64_characters_and_only_the_last_is_padded()
    {
        Parts parts = PartsOf("nistp256");
        byte[] blob = parts.PublicBlob;
        string text = Convert.ToBase64String(blob);
        string file = Text(parts);
        byte[] With(params string[] lines) =>
            Bytes(Change(file, $"{text[..64]}\n{text[64..128]}\n{text[128..]}\n", string.Join('\n', lines) + "\n"));

        AssertKey(With(text[..60], text[60..124], text[124..]), null, parts);
        byte[][] wrong =
        [
            With(text[..68], text[68..132], text[132..]),
            With(
                Convert.ToBase64String(blob.AsSpan(..46)),
                Convert.ToBase64String(blob.AsSpan(46..94)),
                Convert.ToBase64String(blob.AsSpan(94..))
            ),
        ];
        foreach (byte[] changed in wrong)
        {
            SshKeyException error = Refusal(changed);
            Assert.Equal(SshKeyError.Malformed, error.Reason);
            Assert.Contains("Public-Lines", error.Message, StringComparison.Ordinal);
        }
    }

    // Each row would derive a key if it were not refused, some of them for days. A row that is within the limits is told by what
    // comes last, that the passphrase is missing.
    [Fact]
    public void What_a_file_asks_of_Argon2_is_held_against_the_limits_before_it_is_done()
    {
        const SshKeyError Within = SshKeyError.PassphraseRequired;
        const SshKeyError TooLarge = SshKeyError.TooLarge;
        RemoteLimits usual = RemoteLimits.Default;
        RemoteLimits largest = new() { MaxKeyDerivationMemory = 1 << 30, MaxKeyDerivationWork = 1L << 40 };
        RemoteLimits small = new()
        {
            MaxKeyDerivationMemory = 64 * 1024,
            MaxKeyDerivationWork = 256 * 1024,
            MaxKeyDerivationParallelism = 4,
        };
        const uint Most = uint.MaxValue;
        (uint Memory, uint Passes, uint Lanes, RemoteLimits Limits, SshKeyError Reason, string[] Says)[] rows =
        [
            (262_144, 16, 64, usual, Within, []),
            (262_145, 1, 1, usual, TooLarge, ["MaxKeyDerivationMemory is 268435456;", "268436480 bytes"]),
            (262_144, 17, 1, usual, TooLarge, ["MaxKeyDerivationWork is 4294967296;", "17 passes", "268435456 bytes"]),
            (262_144, 16, 65, usual, TooLarge, ["MaxKeyDerivationParallelism is 64;", "65 lanes"]),
            (Most, Most, 1, usual, TooLarge, ["MaxKeyDerivationMemory is 268435456;", "4398046510080 bytes"]),
            (Most, Most, Most / 8, usual, TooLarge, ["MaxKeyDerivationMemory is 268435456;"]),
            (8, 524_288, 1, usual, Within, []),
            (8, 524_289, 1, usual, TooLarge, ["MaxKeyDerivationWork is 4294967296;"]),
            (8, Most, 1, usual, TooLarge, ["MaxKeyDerivationWork is 4294967296;", "4294967295 passes"]),
            (1 << 20, 1_024, 1, largest, Within, []),
            (1 << 20, 1_025, 1, largest, TooLarge, ["MaxKeyDerivationWork is 1099511627776;"]),
            (1 << 20, Most, 1, largest, TooLarge, ["MaxKeyDerivationWork is 1099511627776;"]),
            ((1 << 20) + 1, 1, 1, largest, TooLarge, ["MaxKeyDerivationMemory is 1073741824;"]),
            (64, 4, 4, small, Within, []),
            (65, 1, 1, small, TooLarge, ["MaxKeyDerivationMemory is 65536;", "66560 bytes"]),
            (64, 5, 1, small, TooLarge, ["MaxKeyDerivationWork is 262144;"]),
            (64, 4, 5, small, TooLarge, ["MaxKeyDerivationParallelism is 4;", "5 lanes"]),
        ];

        string file = Text(new Parts { Passphrase = Bytes(Passphrase) });
        List<string> wrong = [];
        foreach ((uint memory, uint passes, uint lanes, RemoteLimits limits, SshKeyError reason, string[] says) in rows)
        {
            string asking = Change(
                file,
                "Argon2-Memory: 8",
                string.Create(CultureInfo.InvariantCulture, $"Argon2-Memory: {memory}")
            );
            asking = Change(asking, "Argon2-Passes: 1", string.Create(CultureInfo.InvariantCulture, $"Argon2-Passes: {passes}"));
            asking = Change(
                asking,
                "Argon2-Parallelism: 1",
                string.Create(CultureInfo.InvariantCulture, $"Argon2-Parallelism: {lanes}")
            );
            Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(Bytes(asking), null, limits).Dispose());
            if (
                thrown is not SshKeyException error
                || error.Reason != reason
                || !says.All(part => error.Message.Contains(part, StringComparison.Ordinal))
            )
            {
                wrong.Add($"{memory} KiB, {passes} passes, {lanes} lanes: {thrown?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // The most work that the default limits allow takes seconds, and this ends in time only if the token is read among it.
    [Fact(Timeout = 10_000)]
    public void A_cancelled_token_stops_Argon2()
    {
        string file = Change(Text(new Parts { Passphrase = Bytes(Passphrase) }), "Argon2-Memory: 8", "Argon2-Memory: 8192");
        byte[] slow = Bytes(Change(file, "Argon2-Passes: 1", "Argon2-Passes: 512"));
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        OperationCanceledException error = Assert.ThrowsAny<OperationCanceledException>(() =>
            PuttyKeyFile.Read(slow, passphrase, RemoteLimits.Default, source.Token).Dispose()
        );
        Assert.Equal(source.Token, error.CancellationToken);
    }

    // Argon2 reads the token once it has made its first blocks of the passphrase, and these are enough to go on without it.
    [Fact]
    public void A_derivation_that_was_cancelled_leaves_nothing_in_memory()
    {
        byte[] file = new Parts { Passphrase = Bytes(Passphrase) }.Write();
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        List<byte[]> buffers = [];
        List<ulong[]> memories = [];
        SecretBuffer.CreatedForTests = buffers.Add;
        Argon2.AllocatedForTests = memories.Add;
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                PuttyKeyFile.Read(file, passphrase, RemoteLimits.Default, new CancellationToken(canceled: true)).Dispose()
            );
        }
        finally
        {
            SecretBuffer.CreatedForTests = null;
            Argon2.AllocatedForTests = null;
        }

        Assert.NotEmpty(buffers);
        Assert.DoesNotContain(buffers, buffer => buffer.AsSpan().ContainsAnyExcept((byte)0));
        Assert.False(Assert.Single(memories).AsSpan().ContainsAnyExcept(0UL));
    }

    // One bit in each byte of each value that the MAC is over, and in the MAC itself. The type and the encryption are not among
    // them: another one is refused before the MAC is looked at.
    [Fact]
    public void A_changed_byte_in_any_field_is_found_by_the_MAC()
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        (int Version, byte[]? Passphrase, SshKeyError Reason)[] kinds =
        [
            (2, null, SshKeyError.Malformed),
            (3, null, SshKeyError.Malformed),
            (2, Bytes(Passphrase), SshKeyError.WrongPassphrase),
            (3, Bytes(Passphrase), SshKeyError.WrongPassphrase),
        ];
        List<string> wrong = [];
        int count = 0;
        foreach ((int version, byte[]? secret, SshKeyError reason) in kinds)
        {
            Parts good = new() { Version = version, Passphrase = secret };
            byte[] mac = good.RightMac();
            byte[] part = good.PaddedPrivatePart();
            List<(string Field, Parts File)> changes =
            [
                .. Flips(good.Comment).Select(value => ("comment", good with { Comment = value, Mac = mac })),
                .. Flips(RfcPublicKey).Select(value => ("public half", good with { PublicBlob = Blob(value), Mac = mac })),
                .. Flips(part).Select(value => ("private part", good with { PrivatePart = value, Mac = mac })),
                .. Flips(mac).Select(value => ("MAC", good with { Mac = value })),
                ("a comment without its last byte", good with { Comment = good.Comment[..^1], Mac = mac }),
            ];
            foreach ((string field, Parts file) in changes)
            {
                count++;
                Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(file.Write(), passphrase).Dispose());
                if (thrown is not SshKeyException error || error.Reason != reason)
                {
                    wrong.Add($"{field} in version {version}: {thrown?.ToString() ?? "it was read"}");
                }
            }

            AssertKey((good with { Mac = mac }).Write(), passphrase, good);
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(count > 400, $"{count} changes");
    }

    // Whatever loads is the key that the file held: a digit of the MAC in capitals is the same digit, and the last character of
    // base64 has bits that stand for nothing. Nothing but an SshKeyException comes out.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_changed_bit_of_the_text_never_makes_another_key(int version)
    {
        Parts parts = new() { Version = version, Passphrase = Bytes(Passphrase) };
        byte[] file = parts.Write();
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        RemoteLimits limits = new() { MaxKeyDerivationMemory = 64 * 1024, MaxKeyDerivationWork = 256 * 1024 };
        int refused = 0;
        for (int i = 0; i < file.Length; i++)
        {
            byte[] changed = [.. file];
            changed[i] ^= (byte)(1 << (i % 8));
            SshPrivateKey key;
            try
            {
                key = SshPrivateKey.Parse(changed, passphrase, limits);
            }
            catch (SshKeyException)
            {
                refused++;
                continue;
            }

            using (key)
            {
                Assert.True(key.PublicKey.ToString() == parts.PublicLine, $"bit {i % 8} of byte {i} made {key.PublicKey}");
                Assert.Equal("made by a test", key.Comment);
            }
        }

        Assert.InRange(refused, file.Length * 3 / 4, file.Length);
    }

    // The MAC is right in every row, as one who knows the passphrase, or needs none, can make it.
    [Fact]
    public void A_private_part_that_is_not_that_of_the_public_half_is_malformed()
    {
        byte[] otherSeed = [.. RfcSeed];
        otherSeed[31] ^= 1;
        Parts ecdsa = PartsOf("nistp256");
        Parts rsa = PartsOf("rsa");
        byte[][] numbers = [.. FieldsOf(OpenSshKeyFileTests.Rsa1024, 6)];
        (byte[] d, byte[] inverseQ, byte[] p, byte[] q) = (numbers[2], numbers[3], numbers[4], numbers[5]);
        byte[] otherD = [.. d];
        otherD[^1] ^= 2;
        (string Fault, Parts File)[] rows =
        [
            ("another seed", new() { PrivatePart = KeyWire.Field(otherSeed) }),
            ("no seed", new() { PrivatePart = KeyWire.Field([]) }),
            ("no private part", new() { PrivatePart = [] }),
            ("a seed that the file cuts", new() { PrivatePart = KeyWire.Field(RfcSeed)[..^1] }),
            ("a seed longer than the file", new() { PrivatePart = [0xFF, 0xFF, 0xFF, 0xFF, .. RfcSeed] }),
            ("a P-256 key of zero", ecdsa with { PrivatePart = KeyWire.Field([]) }),
            ("a P-256 key of one", ecdsa with { PrivatePart = KeyWire.Field([1]) }),
            ("a negative P-256 key", ecdsa with { PrivatePart = KeyWire.Field([0x80, .. new byte[31]]) }),
            ("a P-256 key of 33 bytes", ecdsa with { PrivatePart = KeyWire.Field([1, .. new byte[32]]) }),
            (
                "the P-256 key of a P-384 file",
                ecdsa with
                {
                    PublicBlob = PartsOf("nistp384").PublicBlob,
                    Algorithm = "ecdsa-sha2-nistp384",
                }
            ),
            ("an RSA key with another exponent", rsa with { PrivatePart = Fields(otherD, p, q, inverseQ) }),
            ("an RSA key with its primes swapped", rsa with { PrivatePart = Fields(d, q, p, inverseQ) }),
            ("an RSA key in OpenSSH's order", rsa with { PrivatePart = Fields(d, inverseQ, p, q) }),
            ("an RSA key without its last number", rsa with { PrivatePart = Fields(d, p, q) }),
            ("an RSA key without a prime", rsa with { PrivatePart = Fields(d, [], q, inverseQ) }),
        ];
        List<string> wrong = [];
        foreach ((string fault, Parts file) in rows)
        {
            Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(file.Write()).Dispose());
            if (thrown is not SshKeyException { Reason: SshKeyError.Malformed })
            {
                wrong.Add($"{fault}: {thrown?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // A signature does not show it on every system: Windows works the number out by itself.
    [Fact]
    public void An_RSA_key_in_which_only_the_inverse_of_a_prime_is_wrong_is_malformed()
    {
        Parts rsa = PartsOf("rsa");
        AssertKey(rsa.Write(), null, rsa);
        byte[][] numbers = [.. FieldsOf(OpenSshKeyFileTests.Rsa1024, 6)];
        foreach (byte[] inverseQ in new byte[][] { [.. numbers[3][..^1], (byte)(numbers[3][^1] ^ 1)], [1], [] })
        {
            Parts changed = rsa with { PrivatePart = Fields(numbers[2], numbers[4], numbers[5], inverseQ) };
            Assert.Equal(SshKeyError.Malformed, Refusal(changed.Write()).Reason);
        }
    }

    // The fuzz target comes this way too, without a MAC in front.
    [Fact]
    public void A_private_part_alone_makes_a_key()
    {
        using SshPrivateKey key = PuttyKeyFile.ReadPrivatePart(
            "ssh-ed25519",
            Blob(RfcPublicKey),
            [.. KeyWire.Field(RfcSeed), 1, 2, 3],
            "a comment",
            RemoteLimits.Default
        );
        Assert.Equal(Blob(RfcPublicKey), key.PublicKey.Blob.ToArray());
        Assert.Equal("a comment", key.Comment);
        SshKeyException unsupported = Assert.Throws<SshKeyException>(() =>
            PuttyKeyFile
                .ReadPrivatePart("ssh-dss", KeyWire.Text("ssh-dss"), KeyWire.Field(RfcSeed), "", RemoteLimits.Default)
                .Dispose()
        );
        Assert.Equal(SshKeyError.Unsupported, unsupported.Reason);
        SshKeyException anotherType = Assert.Throws<SshKeyException>(() =>
            PuttyKeyFile
                .ReadPrivatePart("ssh-rsa", Blob(RfcPublicKey), KeyWire.Field(RfcSeed), "", RemoteLimits.Default)
                .Dispose()
        );
        Assert.Equal(SshKeyError.Malformed, anotherType.Reason);
    }

    // PuTTYgen fills up the last block with the start of a digest, and an old version of it with more than one block.
    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(28)]
    public void What_follows_the_numbers_of_the_key_is_ignored(int count)
    {
        Parts parts = new() { PrivatePart = [.. KeyWire.Field(RfcSeed), .. Enumerable.Repeat((byte)0xEE, count)] };
        AssertKey(parts.Write(), null, parts);
        Parts encrypted = parts with { Passphrase = Bytes(Passphrase) };
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        AssertKey(encrypted.Write(), passphrase, parts);
    }

    [Fact]
    public void Each_kind_of_line_end_is_read_and_what_follows_the_MAC_is_not()
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (int version in new[] { 2, 3 })
        {
            Parts parts = new() { Version = version, Passphrase = Bytes(Passphrase) };
            string file = Text(parts);
            string[] lines = file.TrimEnd('\n').Split('\n');
            string mixed = string.Concat(
                lines.Select(
                    (line, i) =>
                        line
                        + (
                            i % 3 == 0 ? "\r"
                            : i % 3 == 1 ? "\r\n"
                            : "\n"
                        )
                )
            );
            string[] same =
            [
                file.Replace("\n", "\r\n", StringComparison.Ordinal),
                file.Replace("\n", "\r", StringComparison.Ordinal),
                mixed,
                file.TrimEnd('\n'),
                file + "\n\nComment: another\r\nPuTTY-User-Key-File-9: x\0\u00FF",
            ];
            foreach (string text in same)
            {
                AssertKey(Bytes(text), passphrase, parts);
            }
        }
    }

    [Fact]
    public void A_comment_comes_as_it_stands_with_bad_UTF8_replaced()
    {
        (byte[] Stored, string Expected)[] rows =
        [
            ([], ""),
            ([.. " two: words\t "u8], " two: words\t "),
            ([.. "caf\u00E9 \u001B[31m"u8, 0xFF, 0], "caf\u00E9 \u001B[31m\uFFFD\0"),
        ];
        foreach ((byte[] stored, string expected) in rows)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(new Parts { Comment = stored }.Write());
            Assert.Equal(expected, key.Comment);
        }
    }

    // PuTTY takes the bytes of its window, which are not always UTF-8.
    [Fact]
    public void A_passphrase_in_an_old_code_page_is_given_by_its_bytes()
    {
        byte[] typed = [0x63, 0x61, 0x66, 0xE9];
        using RemoteSecret bytes = new(typed);
        using RemoteSecret text = RemoteSecret.FromText("caf\u00E9");
        foreach (int version in new[] { 2, 3 })
        {
            Parts parts = new() { Version = version, Passphrase = typed };
            AssertKey(parts.Write(), bytes, parts);
            Assert.Equal(SshKeyError.WrongPassphrase, Refusal(parts.Write(), text).Reason);
        }
    }

    [Fact]
    public void A_file_cut_anywhere_is_malformed()
    {
        // The line end behind the MAC is the one thing a file can do without.
        foreach (
            Parts parts in new[]
            {
                new Parts { Version = 2 },
                new Parts { Passphrase = Bytes(Passphrase) },
            }
        )
        {
            byte[] file = parts.Write();
            for (int length = 0; length < file.Length - 1; length++)
            {
                SshKeyException error = Refusal(file[..length]);
                if (error.Reason != SshKeyError.Malformed)
                {
                    Assert.Fail($"The file cut to {length} of {file.Length} bytes: {error}");
                }
            }
        }
    }

    // The name of an algorithm goes into the message, and it is a stranger's.
    [Fact]
    public void Text_of_the_file_reaches_a_message_escaped_and_cut()
    {
        string name = "\u001B]0;x\u0007" + new string('a', 10_000);
        SshKeyException error = Refusal(new Parts { Algorithm = name, PublicBlob = KeyWire.Text(name) }.Write());
        Assert.Equal(SshKeyError.Unsupported, error.Reason);
        Assert.DoesNotContain("\u001B", error.Message, StringComparison.Ordinal);
        Assert.Contains(@"\u001B]0;x\u0007aaa", error.Message, StringComparison.Ordinal);
        Assert.InRange(error.Message.Length, 1, 300);
    }

    [Fact]
    public void No_buffer_is_sized_from_a_number_that_the_file_only_claims()
    {
        string file = Text(new Parts { Passphrase = Bytes(Passphrase) });
        List<long> requested = [];
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            Assert.Equal(
                SshKeyError.Malformed,
                Refusal(Bytes(Change(file, "Public-Lines: 2", "Public-Lines: 4294967295"))).Reason
            );
            Assert.Equal(
                SshKeyError.Malformed,
                Refusal(Bytes(Change(file, "Private-Lines: 1", "Private-Lines: 44739243"))).Reason
            );
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.NotEmpty(requested);
        Assert.InRange(requested.Max(), 1, file.Length);
    }

    // The decoded private part, what the passphrase was made into, and the decrypted part, whichever way the reading ends. A key
    // that was loaded is disposed first, because a seed stays with an Ed25519 key.
    [Fact]
    public void Nothing_of_a_key_is_left_in_memory()
    {
        byte[] locked = Bytes(Passphrase);
        byte[] wrongMac = new byte[32];
        byte[][] files =
        [
            new Parts().Write(),
            new Parts { Passphrase = locked }.Write(),
            new Parts { Version = 2, Passphrase = locked }.Write(),
            new Parts { Mac = wrongMac }.Write(),
            new Parts { Passphrase = locked, Mac = wrongMac }.Write(),
            new Parts { Passphrase = locked, PrivatePart = KeyWire.Field([.. RfcSeed, 1]) }.Write(),
            new Parts { Passphrase = locked, PrivatePart = KeyWire.Field(RfcPublicKey) }.Write(),
            (PartsOf("rsa") with { Passphrase = locked }).Write(),
            (PartsOf("nistp521") with { Passphrase = locked }).Write(),
        ];
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (byte[] file in files)
        {
            List<byte[]> buffers = [];
            SecretBuffer.CreatedForTests = buffers.Add;
            try
            {
                SshPrivateKey.Parse(file, passphrase).Dispose();
            }
            catch (SshKeyException)
            {
                // What it held is to be cleared all the same.
            }
            finally
            {
                SecretBuffer.CreatedForTests = null;
            }

            Assert.NotEmpty(buffers);
            Assert.DoesNotContain(buffers, buffer => buffer.AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    // A login asks a file for its public half before it loads it, and goes on with the next file whatever this one is.
    [Fact]
    public void A_damaged_file_shows_nothing_and_throws_nothing()
    {
        string file = Text(new Parts { Passphrase = Bytes(Passphrase) });
        string[] damaged =
        [
            "",
            "PuTTY-User-Key-File-3",
            Change(file, "File-3", "File-1"),
            Change(file, "File-3", "File-4"),
            Change(file, "Comment", "Komment"),
            Change(file, "Public-Lines: 2", "Public-Lines: 3"),
        ];
        foreach (string text in damaged)
        {
            Assert.Null(PuttyKeyFile.ReadPublicHalf(Bytes(text), RemoteLimits.Default));
            Assert.Null(SshPrivateKey.ReadPublicHalf(Bytes(text), RemoteLimits.Default));
            Assert.Null(PuttyKeyFile.ReadCertificate(Bytes(text), RemoteLimits.Default));
            Assert.False(PuttyKeyFile.IsEncrypted(Bytes(text)));
        }

        Assert.Null(PuttyKeyFile.ReadPublicHalf(new Parts { PublicBlob = [1] }.Write(), RemoteLimits.Default));
        Assert.Null(PuttyKeyFile.ReadPublicHalf(new Parts { Algorithm = "ssh-rsa" }.Write(), RemoteLimits.Default));
    }

    // What stands in the clear is shown also when nothing opens the rest: a key like that may be in the agent.
    [Fact]
    public void The_public_half_is_shown_whatever_becomes_of_the_private_one()
    {
        string file = Text(new Parts { Passphrase = Bytes(Passphrase) });
        string[] rows =
        [
            file,
            Change(file, "aes256-cbc", "rot13"),
            Change(file, "Argon2id", "scrypt"),
            file[..file.IndexOf("Key-Derivation", StringComparison.Ordinal)],
        ];
        foreach (string text in rows)
        {
            Assert.True(PuttyKeyFile.IsEncrypted(Bytes(text)));
            Assert.Equal(Blob(RfcPublicKey), PuttyKeyFile.ReadPublicHalf(Bytes(text), RemoteLimits.Default)?.Blob.ToArray());
            Assert.Null(PuttyKeyFile.ReadCertificate(Bytes(text), RemoteLimits.Default));
        }

        SshPublicKey? unknown = PuttyKeyFile.ReadPublicHalf(OfType("ssh-dss").Write(), RemoteLimits.Default);
        Assert.Equal("ssh-dss", unknown?.KeyType);
        Assert.False(unknown?.IsSupported);
    }

    [Fact]
    public void A_file_is_told_by_how_it_starts_whatever_its_version()
    {
        Assert.True(PuttyKeyFile.Matches("PuTTY-User-Key-File-3: ssh-ed25519\n"u8));
        Assert.True(PuttyKeyFile.Matches("PuTTY-User-Key-File-1: ssh-rsa\r\n"u8));
        Assert.True(PuttyKeyFile.Matches("PuTTY-User-Key-File-"u8));
        Assert.False(PuttyKeyFile.Matches("PuTTY-User-Key-File"u8));
        Assert.False(PuttyKeyFile.Matches("\nPuTTY-User-Key-File-3: ssh-ed25519\n"u8));
        Assert.False(PuttyKeyFile.Matches("putty-user-key-file-3: ssh-ed25519\n"u8));
        Assert.False(PuttyKeyFile.Matches(OpenSshKeyFileTests.Bytes(OpenSshKeyFileTests.Ed25519)));
        Assert.False(PuttyKeyFile.Matches([]));
    }

    // The public half and the comment are taken from the text of the file here, and the private half is right when it signs for
    // the public one.
    private static void AssertRecordedKey(byte[] file, RemoteSecret? passphrase, string keyType)
    {
        string[] lines = Encoding.ASCII.GetString(file).ReplaceLineEndings("\n").Split('\n');
        int publicLines = Array.FindIndex(lines, line => line.StartsWith("Public-Lines: ", StringComparison.Ordinal));
        int count = int.Parse(lines[publicLines]["Public-Lines: ".Length..], CultureInfo.InvariantCulture);
        string publicLine = $"{keyType} {string.Concat(lines.Skip(publicLines + 1).Take(count))}";
        Assert.True(PuttyKeyFile.Matches(file));
        Assert.Equal(publicLine, PuttyKeyFile.ReadPublicHalf(file, RemoteLimits.Default)?.ToString());
        Assert.Null(PuttyKeyFile.ReadCertificate(file, RemoteLimits.Default));

        using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase);
        Assert.Equal(publicLine, key.PublicKey.ToString());
        Assert.Equal(lines[2], "Comment: " + key.Comment);
        Assert.Empty(key.Certificates);
        Assert.Null(key.CertificateFailure);
        OpenSshKeyFileTests.AssertSigns(key, publicLine);
    }

    // The file loads, and gives the key of `parts`.
    private static void AssertKey(byte[] file, RemoteSecret? passphrase, Parts parts)
    {
        using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase);
        Assert.Equal(parts.PublicLine, key.PublicKey.ToString());
        Assert.Equal("made by a test", key.Comment);
        Assert.Empty(key.Certificates);
        OpenSshKeyFileTests.AssertSigns(key, parts.PublicLine);
    }

    private static SshKeyException Refusal(byte[] file, RemoteSecret? passphrase = null, RemoteLimits? limits = null) =>
        Assert.Throws<SshKeyException>(() => SshPrivateKey.Parse(file, passphrase, limits).Dispose());

    private static byte[] Recorded(string name)
    {
        string path = RepositoryFiles.Path("tests/assets/verification/remote-vectors/ppk.json");
        using JsonDocument extract = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement file = extract
            .RootElement.GetProperty("files")
            .EnumerateArray()
            .Single(e => e.GetProperty("name").GetString() == name);
        return file.GetProperty("content").GetBytesFromBase64();
    }

    // A file is bytes, and Latin-1 has one character for each, so a test can change it as text.
    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);

    private static string Text(Parts parts) => Encoding.Latin1.GetString(parts.Write());

    private static string Change(string file, string part, string with)
    {
        Assert.Equal(2, file.Split(part).Length);
        return file.Replace(part, with, StringComparison.Ordinal);
    }

    // The same bytes with one bit changed, for each of them.
    private static IEnumerable<byte[]> Flips(byte[] value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            byte[] changed = [.. value];
            changed[i] ^= 1;
            yield return changed;
        }
    }

    // A file with RFC 8032's key and the certificate that `builder` makes in the place of its public half.
    private static byte[] Certified(CertificateBuilder builder) =>
        new Parts { Algorithm = "ssh-ed25519-cert-v01@openssh.com", PublicBlob = builder.Blob() }.Write();

    private static string CertificateType(string keyType) => $"{keyType}-cert-v01@openssh.com";

    // A file of a type that this module does not load, whose public half has that type as well.
    private static Parts OfType(string keyType) => new() { Algorithm = keyType, PublicBlob = KeyWire.Text(keyType) };

    private static Parts PartsOf(string name) =>
        name switch
        {
            "ed25519" => new Parts(),
            "nistp256" => Ecdsa(OpenSshKeyFileTests.P256, OpenSshKeyFileTests.P256Public),
            "nistp384" => Ecdsa(OpenSshKeyFileTests.P384, OpenSshKeyFileTests.P384Public),
            "nistp521" => Ecdsa(OpenSshKeyFileTests.P521, OpenSshKeyFileTests.P521Public),
            "rsa" => Rsa(OpenSshKeyFileTests.Rsa1024, OpenSshKeyFileTests.Rsa1024Public),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    // Behind the curve and the point stands the private number, as PuTTY has it too.
    private static Parts Ecdsa(string openSshFile, string publicLine) =>
        Of(publicLine) with
        {
            PrivatePart = KeyWire.Field(FieldsOf(openSshFile, 3)[2]),
        };

    // OpenSSH's order is the modulus, both exponents, q^-1 mod p and the primes.
    private static Parts Rsa(string openSshFile, string publicLine)
    {
        List<byte[]> numbers = FieldsOf(openSshFile, 6);
        return Of(publicLine) with { PrivatePart = Fields(numbers[2], numbers[4], numbers[5], numbers[3]) };
    }

    private static Parts Of(string publicLine)
    {
        string[] words = publicLine.Split(' ');
        return new Parts { Algorithm = words[0], PublicBlob = Convert.FromBase64String(words[1]) };
    }

    // The first strings behind the key's type in the private section of a file of OpenSSH's (PROTOCOL.key).
    private static List<byte[]> FieldsOf(string openSshFile, int count)
    {
        ReadOnlySpan<byte> rest = Convert.FromBase64String(openSshFile[PemEncoding.Find(openSshFile).Base64Data]);
        rest = rest["openssh-key-v1\0".Length..];
        _ = Take(ref rest);
        _ = Take(ref rest);
        _ = Take(ref rest);
        rest = rest[sizeof(uint)..];
        _ = Take(ref rest);
        rest = rest[(3 * sizeof(uint))..];
        _ = Take(ref rest);
        List<byte[]> fields = [];
        while (fields.Count < count)
        {
            fields.Add(Take(ref rest));
        }

        return fields;
    }

    private static byte[] Take(ref ReadOnlySpan<byte> rest)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(rest);
        byte[] field = rest.Slice(sizeof(uint), length).ToArray();
        rest = rest[(sizeof(uint) + length)..];
        return field;
    }

    private static byte[] Blob(byte[] publicKey) => [.. KeyWire.Text("ssh-ed25519"), .. KeyWire.Field(publicKey)];

    private static byte[] Fields(params byte[][] values) => [.. values.SelectMany(value => KeyWire.Field(value))];

    // The values of a file, each of which a test can change. Left as they are, they make a good file of version 3 that is not
    // encrypted. The tests of a load and of a login write their files with it too.
    internal sealed record Parts
    {
        public int Version { get; init; } = 3;

        public string Algorithm { get; init; } = "ssh-ed25519";

        public byte[] Comment { get; init; } = [.. "made by a test"u8];

        public byte[] PublicBlob { get; init; } = Blob(RfcPublicKey);

        // In the clear, and without the padding that an encrypted file adds.
        public byte[] PrivatePart { get; init; } = KeyWire.Field(RfcSeed);

        // Null for a file that is not encrypted.
        public byte[]? Passphrase { get; init; }

        public string Derivation { get; init; } = "Argon2id";

        // In KiB.
        public int Memory { get; init; } = 8;

        public int Passes { get; init; } = 1;

        public int Parallelism { get; init; } = 1;

        public byte[] Salt { get; init; } = [.. Enumerable.Range(0, 16).Select(i => (byte)i)];

        // Null for the right one.
        public byte[]? Mac { get; init; }

        // What the private lines hold. Null for the private part, encrypted where there is a passphrase.
        public byte[]? Stored { get; init; }

        // The public half as a .pub file has it.
        public string PublicLine => $"{Algorithm} {Convert.ToBase64String(PublicBlob)}";

        private string Encryption => Passphrase is null ? "none" : "aes256-cbc";

        public byte[] Write()
        {
            var text = new StringBuilder();
            Add(text, $"PuTTY-User-Key-File-{Version}", Algorithm);
            Add(text, "Encryption", Encryption);
            Add(text, "Comment", Encoding.Latin1.GetString(Comment));
            AddLines(text, "Public-Lines", PublicBlob);
            if (Version == 3 && Passphrase is not null)
            {
                Add(text, "Key-Derivation", Derivation);
                Add(text, "Argon2-Memory", Memory.ToString(CultureInfo.InvariantCulture));
                Add(text, "Argon2-Passes", Passes.ToString(CultureInfo.InvariantCulture));
                Add(text, "Argon2-Parallelism", Parallelism.ToString(CultureInfo.InvariantCulture));
                Add(text, "Argon2-Salt", Convert.ToHexString(Salt));
            }

            AddLines(text, "Private-Lines", Stored ?? Encrypt(PaddedPrivatePart()));
            Add(text, "Private-MAC", Convert.ToHexStringLower(Mac ?? RightMac()));
            return Bytes(text.ToString());
        }

        public byte[] PaddedPrivatePart()
        {
            int missing = Passphrase is null ? 0 : (16 - (PrivatePart.Length % 16)) % 16;
            return [.. PrivatePart, .. Enumerable.Repeat((byte)0xA5, missing)];
        }

        public byte[] RightMac()
        {
            byte[] data = Fields(Bytes(Algorithm), Bytes(Encryption), Comment, PublicBlob, PaddedPrivatePart());
            HashAlgorithmName hash = Version == 2 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256;
            return CryptographicOperations.HmacData(hash, Keys().Mac, data);
        }

        private byte[] Encrypt(byte[] padded)
        {
            if (Passphrase is null)
            {
                return padded;
            }

            (byte[] key, byte[] iv, _) = Keys();
            using Aes aes = Aes.Create();
            aes.SetKey(key);
            return aes.EncryptCbc(padded, iv, PaddingMode.None);
        }

        private (byte[] Key, byte[] Iv, byte[] Mac) Keys()
        {
            byte[] passphrase = Passphrase ?? [];
            if (Version == 2)
            {
                byte[] key = [.. Sha1([0, 0, 0, 0, .. passphrase]), .. Sha1([0, 0, 0, 1, .. passphrase])];
                return (key[..32], new byte[16], Sha1([.. "putty-private-key-file-mac-key"u8, .. passphrase]));
            }

            if (Passphrase is null)
            {
                return ([], [], []);
            }

            Argon2Kind kind = Derivation switch
            {
                "Argon2id" => Argon2Kind.Id,
                "Argon2i" => Argon2Kind.I,
                _ => Argon2Kind.D,
            };
            byte[] keys = new byte[32 + 16 + 32];
            Argon2.Derive(kind, passphrase, Salt, [], [], Parallelism, Memory, Passes, keys, CancellationToken.None);
            return (keys[..32], keys[32..48], keys[48..]);
        }

        private static byte[] Sha1(byte[] data) => CryptographicOperations.HashData(HashAlgorithmName.SHA1, data);

        private static void Add(StringBuilder text, string name, string value) =>
            text.Append(name).Append(": ").Append(value).Append('\n');

        private static void AddLines(StringBuilder text, string name, byte[] data)
        {
            char[][] lines = [.. Convert.ToBase64String(data).Chunk(64)];
            Add(text, name, lines.Length.ToString(CultureInfo.InvariantCulture));
            foreach (char[] line in lines)
            {
                text.Append(line).Append('\n');
            }
        }
    }
}
