using System.Diagnostics;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// PKCS#8, PKCS#1 and SEC 1 in PEM. The constants at the end are test keys, used nowhere else: the keys of OpenSshKeyFileTests as
// ssh-keygen 10.6p2 writes them with -m PEM and -m PKCS8, and as OpenSSL 4.1 writes them where ssh-keygen offers no choice. What
// a test builds itself it builds with .NET's own writer of ASN.1.
public sealed class PemKeyFileTests
{
    private const string Ed25519Oid = "1.3.101.112";
    private const string RsaOid = "1.2.840.113549.1.1.1";
    private const string EcOid = "1.2.840.10045.2.1";
    private const string NistP256Oid = "1.2.840.10045.3.1.7";
    private const string NistP384Oid = "1.3.132.0.34";
    private const string NistP521Oid = "1.3.132.0.35";
    private const string Pbkdf2Oid = "1.2.840.113549.1.5.12";
    private const string HmacSha256Oid = "1.2.840.113549.2.9";
    private const string Aes256CbcOid = "2.16.840.1.101.3.4.1.42";

    // The base point of each curve, x and y (SEC 2, FIPS 186-4).
    private const string BaseP256 =
        "6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"
        + "4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5";
    private const string BaseP384 =
        "aa87ca22be8b05378eb1c71ef320ad746e1d3b628ba79b9859f741e082542a385502f25dbf55296c3a545e3872760ab7"
        + "3617de4a96262c6f5d9e98bf9292dc29f8f41dbd289a147ce9da3113b5f0b8c00a60b1ce1d7e819d7a431d7c90ea0e5f";
    private const string BaseP521 =
        "00c6858e06b70404e9cd9e3ecb662395b4429c648139053fb521f828af606b4d3d"
        + "baa14b5e77efe75928fe1dc127a2ffa8de3348b3c1856a429bf97e7e31c2e5bd66"
        + "011839296a789a3bc0045c8a5fb42c7d1bd998f54449579b446817afbd17273e66"
        + "2c97ee72995ef42640c550b9013fad0761353c7086a272c24088be94769fd16650";

    private static readonly Asn1Tag Tag0 = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag Tag1 = new(TagClass.ContextSpecific, 1);

    // The file, and the key as ssh-keygen wrote it into a .pub file.
    private static readonly Dictionary<string, (string File, string PublicKey)> Plain = new()
    {
        ["PKCS#8, ed25519"] = (Ed25519Pkcs8, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, nistp256"] = (P256Pkcs8, OpenSshKeyFileTests.P256Public),
        ["PKCS#8, nistp384"] = (P384Pkcs8, OpenSshKeyFileTests.P384Public),
        ["PKCS#8, nistp521"] = (P521Pkcs8, OpenSshKeyFileTests.P521Public),
        ["PKCS#8, rsa"] = (RsaPkcs8, OpenSshKeyFileTests.Rsa1024Public),
        ["SEC 1, nistp256"] = (P256Sec1, OpenSshKeyFileTests.P256Public),
        ["SEC 1, nistp384"] = (P384Sec1, OpenSshKeyFileTests.P384Public),
        ["SEC 1, nistp521"] = (P521Sec1, OpenSshKeyFileTests.P521Public),
        ["PKCS#1, rsa"] = (RsaPkcs1, OpenSshKeyFileTests.Rsa1024Public),
        ["SEC 1 without its public half"] = (P256Sec1NoPublic, OpenSshKeyFileTests.P256Public),
        ["PKCS#8 without its public half"] = (P256Pkcs8NoPublic, OpenSshKeyFileTests.P256Public),
    };

    private static readonly Dictionary<string, (string File, string PublicKey)> Encrypted = new()
    {
        ["PKCS#8, SHA-256, AES-128"] = (Ed25519Pkcs8Locked, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, SHA-1, AES-128"] = (Ed25519Sha1Aes128, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, SHA-256, AES-192"] = (Ed25519Sha256Aes192, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, SHA-384, AES-256"] = (Ed25519Sha384Aes256, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, SHA-512, AES-256"] = (Ed25519Sha512Aes256, OpenSshKeyFileTests.Ed25519Public),
        ["PKCS#8, rsa"] = (RsaPkcs8Locked, OpenSshKeyFileTests.Rsa1024Public),
        ["traditional, AES-128, rsa"] = (RsaPkcs1Locked, OpenSshKeyFileTests.Rsa1024Public),
        ["traditional, AES-128, nistp256"] = (P256Sec1Locked, OpenSshKeyFileTests.P256Public),
        ["traditional, AES-192, nistp256"] = (P256Sec1Aes192, OpenSshKeyFileTests.P256Public),
        ["traditional, AES-256, nistp256"] = (P256Sec1Aes256, OpenSshKeyFileTests.P256Public),
    };

    // Of the Ed25519 key.
    private static readonly byte[] Seed = Decode(Ed25519Pkcs8)[^32..];

    public static TheoryData<string> PlainNames => [.. Plain.Keys];

    public static TheoryData<string> EncryptedNames => [.. Encrypted.Keys];

    [Theory]
    [MemberData(nameof(PlainNames))]
    public void A_file_of_each_form_is_read(string name)
    {
        (string text, string publicKey) = Plain[name];
        byte[] file = Bytes(text);
        Assert.True(PemKeyFile.Matches(file));
        Assert.False(OpenSshKeyFile.Matches(file));
        Assert.False(PemKeyFile.IsEncrypted(file));
        Assert.Equal(publicKey, PemKeyFile.ReadPublicHalf(file, RemoteLimits.Default)?.ToString());

        using SshPrivateKey key = SshPrivateKey.Parse(file);
        Assert.Equal(publicKey, key.PublicKey.ToString());
        Assert.Equal("", key.Comment);
        OpenSshKeyFileTests.AssertSigns(key, publicKey);
    }

    [Theory]
    [MemberData(nameof(EncryptedNames))]
    public void An_encrypted_file_of_each_form_opens_with_its_passphrase_alone(string name)
    {
        (string text, string publicKey) = Encrypted[name];
        byte[] file = Bytes(text);
        Assert.True(PemKeyFile.Matches(file));
        Assert.True(PemKeyFile.IsEncrypted(file));
        Assert.Null(PemKeyFile.ReadPublicHalf(file, RemoteLimits.Default));

        using RemoteSecret passphrase = RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase);
        using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase);
        Assert.Equal(publicKey, key.PublicKey.ToString());
        OpenSshKeyFileTests.AssertSigns(key, publicKey);

        Assert.Equal(SshKeyError.WrongPassphrase, Refusal(text, "correct horsE").Reason);
        Assert.Equal(SshKeyError.WrongPassphrase, Refusal(text, "").Reason);
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(text).Reason);
    }

    // Nothing vouches for these files but their padding, which a wrong key gets right once in about 256 times. These two do: the
    // passphrases were looked for.
    [Theory]
    [InlineData("traditional, AES-128, nistp256", "wrong 89")]
    [InlineData("PKCS#8, SHA-256, AES-128", "wrong 97")]
    public void A_wrong_passphrase_whose_padding_holds_is_still_a_wrong_one(string name, string passphrase)
    {
        SshKeyException error = Refusal(Encrypted[name].File, passphrase);
        Assert.Equal(SshKeyError.WrongPassphrase, error.Reason);
        Assert.IsType<AsnContentException>(error.InnerException);
    }

    // With the passphrase and without it, so that nobody is asked for one in vain.
    [Fact]
    public void What_is_not_supported_is_named()
    {
        (string File, string Says)[] rows =
        [
            (PbeMd5Des, "PBES1 (MD5 with DES)"),
            (PbeSha1TripleDes, "PBES1 (SHA-1 with 3DES)"),
            (PbeSha1Rc2, "PBES1 (SHA-1 with 40-bit RC2)"),
            (Pbes2Scrypt, "scrypt"),
            (Pbes2TripleDes, "3DES"),
            (Pbes2Sha224, "SHA-224"),
            (P256Sec1TripleDes, "DES-EDE3-CBC"),
            (P256Sec1Camellia, "CAMELLIA-256-CBC"),
            (Ed448, "Ed448"),
            (X25519, "X25519"),
            (Secp256k1, "secp256k1"),
            (Brainpool, "brainpoolP256r1"),
            (P256Explicit, "explicit parameters"),
            (Pem("PRIVATE KEY", Pkcs8("1.2.840.10040.4.1", [2, 1, 5])), "DSA"),
            (Pem("PRIVATE KEY", Pkcs8("1.2.840.113549.1.1.10", [2, 1, 5])), "RSA-PSS"),
            (Pem("PRIVATE KEY", Pkcs8("1.2.3.4.5", [2, 1, 5])), "1.2.3.4.5"),
            (Pem("PRIVATE KEY", Pkcs8(EcOid, Sec1([1]), "1.3.132.0.33")), "P-224"),
            (Pem("RSA PRIVATE KEY", Pkcs1(RsaNumbers(), version: 1)), "more than two primes"),
            (Pem("DSA PRIVATE KEY", [1]), "DSA PRIVATE KEY"),
            (Pem("CERTIFICATE", [1]), "CERTIFICATE"),
            (Pem("PUBLIC KEY", [1]), "PUBLIC KEY"),
            (P256Sec1Locked.Replace("EC PRIVATE", "DSA PRIVATE", StringComparison.Ordinal), "DSA PRIVATE KEY"),
            (P256Sec1Locked.Replace("EC PRIVATE", "PRIVATE", StringComparison.Ordinal), "PKCS#8"),
        ];

        List<string> wrong = [];
        foreach ((string file, string says) in rows)
        {
            foreach (string? passphrase in new[] { null, OpenSshKeyFileTests.Passphrase })
            {
                SshKeyException error = Refusal(file, passphrase);
                if (error.Reason != SshKeyError.Unsupported || !error.Message.Contains(says, StringComparison.Ordinal))
                {
                    wrong.Add($"{says}: {error}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // A label of the traditional form is any text between the dashes, a terminal's included.
    [Fact]
    public void A_label_reaches_a_message_escaped()
    {
        string file = P256Sec1Locked.Replace("EC PRIVATE", "\u001B[31mPRIVATE", StringComparison.Ordinal);
        SshKeyException error = Refusal(file);
        Assert.Equal(SshKeyError.Unsupported, error.Reason);
        Assert.DoesNotContain("\u001B", error.Message, StringComparison.Ordinal);
        Assert.Contains(@"\u001B[31mPRIVATE KEY", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_around_the_block_line_ends_and_other_blocks_do_not_matter()
    {
        string certificate = Pem("CERTIFICATE", new byte[200]) + "\n";
        string parameters = Pem("EC PARAMETERS", [6, 8, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 3, 1, 7]) + "\n";
        string[] plain =
        [
            P256Sec1 + "\n",
            P256Sec1.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n",
            "Bag Attributes\n    friendlyName: test\n" + P256Sec1 + "\nthe end\n",
            certificate + P256Sec1,
            P256Sec1 + "\n" + certificate,
            parameters + P256Sec1,
        ];
        foreach (string file in plain)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(Bytes(file));
            Assert.Equal(OpenSshKeyFileTests.P256Public, key.PublicKey.ToString());
        }

        string[] encrypted =
        [
            P256Sec1Locked + "\n",
            P256Sec1Locked.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n",
            parameters + P256Sec1Locked,
            certificate + P256Sec1Locked + "\n" + certificate,
            P256Sec1Locked.Replace("4,ENCRYPTED", " 4, ENCRYPTED ", StringComparison.Ordinal),
            P256Sec1Locked.Replace("DEK-Info", "X-Made-By: somebody\nDEK-Info", StringComparison.Ordinal),
        ];
        using RemoteSecret passphrase = RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase);
        foreach (string file in encrypted)
        {
            Assert.True(PemKeyFile.IsEncrypted(Bytes(file)));
            using SshPrivateKey key = SshPrivateKey.Parse(Bytes(file), passphrase);
            Assert.Equal(OpenSshKeyFileTests.P256Public, key.PublicKey.ToString());
        }
    }

    // Header lines or none: the blocks count in the order of the file.
    [Fact]
    public void Of_several_blocks_the_first_private_key_is_read_or_else_the_first_one_refused()
    {
        string certificate = Pem("CERTIFICATE", new byte[200]) + "\n";
        string message = P256Sec1Locked.Replace("EC PRIVATE KEY", "MESSAGE", StringComparison.Ordinal) + "\n";
        (string File, string PublicKey)[] rows =
        [
            (P256Sec1 + "\n" + Ed25519Pkcs8, OpenSshKeyFileTests.P256Public),
            (P256Sec1Locked + "\n" + Ed25519Pkcs8, OpenSshKeyFileTests.P256Public),
            (Ed25519Pkcs8 + "\n" + P256Sec1Locked, OpenSshKeyFileTests.Ed25519Public),
            (message + certificate + message + message + P256Sec1Locked + "\n" + Ed25519Pkcs8, OpenSshKeyFileTests.P256Public),
            (certificate + message + Ed25519Pkcs8 + "\n" + P256Sec1Locked, OpenSshKeyFileTests.Ed25519Public),
        ];
        using RemoteSecret passphrase = RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase);
        foreach ((string file, string publicKey) in rows)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(Bytes(file), passphrase);
            Assert.Equal(publicKey, key.PublicKey.ToString());
        }

        Assert.Contains("MESSAGE", Refusal(message + certificate).Message, StringComparison.Ordinal);
        Assert.Contains("CERTIFICATE", Refusal(certificate + message).Message, StringComparison.Ordinal);
    }

    // PemEncoding passes such blocks over. To ask it again behind each of them would take a minute for this file.
    [Fact]
    public void A_file_full_of_other_blocks_is_searched_once()
    {
        const string Block = "-----BEGIN A-----\nProc-Type:\n-----END A-----\n";
        string file = string.Concat(Enumerable.Repeat(Block, RemoteLimits.Default.MaxKeyFileLength / Block.Length));
        long started = Stopwatch.GetTimestamp();

        SshKeyException error = Refusal(file);

        TimeSpan took = Stopwatch.GetElapsedTime(started);
        Assert.Equal(SshKeyError.Unsupported, error.Reason);
        Assert.True(took < TimeSpan.FromSeconds(10), $"took {took}");
    }

    [Fact]
    public void A_file_without_a_whole_block_is_malformed()
    {
        string[] files =
        [
            "",
            "\n",
            OpenSshKeyFileTests.Ed25519Public,
            "PuTTY-User-Key-File-3: ssh-ed25519\nEncryption: none\n",
            "-----BEGIN PRIVATE KEY-----",
            P256Sec1[..^1],
            P256Sec1Locked[..^1],
            P256Sec1.Replace("END EC", "END RSA", StringComparison.Ordinal),
            P256Sec1Locked.Replace("END EC", "END RSA", StringComparison.Ordinal),
            P256Sec1Locked.Replace("END EC", "END DH", StringComparison.Ordinal),
            P256Sec1.Replace("END EC PRIVATE KEY", "END EC PRIVATE KE", StringComparison.Ordinal),
            Ed25519Pkcs8.Replace("MC4C", "MC!C", StringComparison.Ordinal),
        ];
        foreach (string file in files)
        {
            Assert.False(PemKeyFile.Matches(Bytes(file)));
            Assert.False(PemKeyFile.IsEncrypted(Bytes(file)));
            Assert.Null(SshPrivateKey.ReadPublicHalf(Bytes(file), RemoteLimits.Default));
            AssertReason(SshKeyError.Malformed, file, OpenSshKeyFileTests.Passphrase);
        }
    }

    [Fact]
    public void Header_lines_that_do_not_say_how_the_key_is_encrypted_are_malformed()
    {
        string info = P256Sec1Locked.Split('\n')[2];
        string data = P256Sec1Locked.Split('\n')[4];

        // What stands in front of it is a whole number of blocks.
        string next = P256Sec1Locked.Split('\n')[5];
        (string Old, string New)[] changes =
        [
            (info, "X-Info: none"),
            ("4,ENCRYPTED", "4,MIC-CLEAR"),
            ("4,ENCRYPTED", ""),
            (info, info[..^1]),
            (info, info + "0"),
            (info, info[..^1] + "G"),
            (info, "DEK-Info: AES-128-CBC"),
            (info, "DEK-Info:"),
            (data, data[..^4]),
            (data, "!" + data[1..]),
            (next, "!" + next[1..]),
            ("\n\n", "\n"),
        ];
        foreach ((string old, string changed) in changes)
        {
            string file = P256Sec1Locked.Replace(old, changed, StringComparison.Ordinal);
            Assert.NotEqual(P256Sec1Locked, file);
            AssertReason(SshKeyError.Malformed, file);
            AssertReason(SshKeyError.Malformed, file, OpenSshKeyFileTests.Passphrase);
        }
    }

    // Each row would run PBKDF2 if it were not refused.
    [Fact]
    public void What_a_file_asks_of_PBKDF2_is_judged_before_it_is_done()
    {
        BigInteger huge = BigInteger.Pow(2, 200);
        (string What, string File, SshKeyError Reason)[] rows =
        [
            ("no iteration", Pbes2(iterations: 0), SshKeyError.Malformed),
            ("less than none", Pbes2(iterations: -1), SshKeyError.Malformed),
            ("far less than none", Pbes2(iterations: -huge), SshKeyError.Malformed),
            ("one more than the limit", Pbes2(iterations: 10_000_001), SshKeyError.TooLarge),
            ("more than an int holds", Pbes2(iterations: 1L << 31), SshKeyError.TooLarge),
            ("more than anything holds", Pbes2(iterations: huge), SshKeyError.TooLarge),
            ("an empty salt", Pbes2(salt: 0), SshKeyError.Malformed),
            ("another key length", Pbes2(keyLength: 16), SshKeyError.Malformed),
            ("a key length that no int holds", Pbes2(keyLength: 1L << 40), SshKeyError.Malformed),
            ("a short IV", Pbes2(iv: 8), SshKeyError.Malformed),
            ("no data", Pbes2(data: 0), SshKeyError.Malformed),
            ("half a block", Pbes2(data: 24), SshKeyError.Malformed),
            ("an HMAC with parameters", Pbes2(hmacParameters: Der(4, [1])), SshKeyError.Malformed),
            ("bytes behind it", Pem("ENCRYPTED PRIVATE KEY", [.. Decode(Pbes2()), 0]), SshKeyError.Malformed),
            ("nothing", Pem("ENCRYPTED PRIVATE KEY", []), SshKeyError.Malformed),
        ];
        List<string> wrong = [];
        foreach ((string what, string file, SshKeyError reason) in rows)
        {
            SshKeyException error = Refusal(file, OpenSshKeyFileTests.Passphrase);
            if (error.Reason != reason)
            {
                wrong.Add($"{what}: {error}");
            }
            else if (reason == SshKeyError.TooLarge)
            {
                Assert.Contains("MaxKeyDerivationIterations is 10000000;", error.Message, StringComparison.Ordinal);
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Contains("for 10000001 iterations", Refusal(Pbes2(iterations: 10_000_001)).Message, StringComparison.Ordinal);
        Assert.Contains("for more than 2,147,483,647", Refusal(Pbes2(iterations: huge)).Message, StringComparison.Ordinal);

        // These are in order, so what is missing is the passphrase.
        AssertReason(SshKeyError.PassphraseRequired, Pbes2(iterations: 10_000_000));
        AssertReason(SshKeyError.PassphraseRequired, Pbes2(keyLength: 32));
        AssertReason(SshKeyError.PassphraseRequired, Pbes2(hmacParameters: []));
        var limits = new RemoteLimits { MaxKeyDerivationIterations = 999 };
        using RemoteSecret passphrase = RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase);
        SshKeyException refused = Assert.Throws<SshKeyException>(() =>
            SshPrivateKey.Parse(Bytes(Pbes2(iterations: 1_000)), passphrase, limits).Dispose()
        );
        Assert.Equal(SshKeyError.TooLarge, refused.Reason);
    }

    [Fact]
    public void A_cancelled_token_is_read_before_PBKDF2_starts()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        using RemoteSecret passphrase = RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase);
        OperationCanceledException error = Assert.ThrowsAny<OperationCanceledException>(() =>
            PemKeyFile.Read(Bytes(Ed25519Pkcs8Locked), passphrase, RemoteLimits.Default, source.Token).Dispose()
        );
        Assert.Equal(source.Token, error.CancellationToken);
    }

    // What came out of a decryption that worked is judged like any other key: only what does not parse is a wrong passphrase.
    [Fact]
    public void A_decrypted_key_that_parses_is_no_wrong_passphrase()
    {
        const string passphrase = "of this test";
        using RemoteSecret secret = RemoteSecret.FromText(passphrase);
        byte[] good = Pkcs8(Ed25519Oid, Octets(Seed));
        using SshPrivateKey key = SshPrivateKey.Parse(Bytes(Encrypt(good, passphrase)), secret);
        Assert.Equal(OpenSshKeyFileTests.Ed25519Public, key.PublicKey.ToString());

        AssertReason(SshKeyError.Unsupported, Encrypt(Decode(X25519), passphrase), passphrase);
        AssertReason(
            SshKeyError.Malformed,
            Encrypt(Pkcs8(Ed25519Oid, Octets(Seed), publicHalf: new byte[32]), passphrase),
            passphrase
        );
        AssertReason(SshKeyError.WrongPassphrase, Encrypt(good[..^1], passphrase), passphrase);
        AssertReason(SshKeyError.WrongPassphrase, Encrypt([], passphrase), passphrase);
    }

    [Fact]
    public void The_halves_of_an_Ed25519_key_have_to_belong_together()
    {
        byte[] publicHalf = SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public).Blob.Span[^32..].ToArray();
        using SshPrivateKey key = Read(Pkcs8(Ed25519Oid, Octets(Seed), version: 1, publicHalf: publicHalf));
        Assert.Equal(OpenSshKeyFileTests.Ed25519Public, key.PublicKey.ToString());

        AssertMalformed(
            Pkcs8(Ed25519Oid, Octets(Seed), version: 1, publicHalf: new byte[32]),
            Pkcs8(Ed25519Oid, Octets(Seed), version: 1, publicHalf: publicHalf[1..]),
            Pkcs8(Ed25519Oid, Octets(Seed), version: 1, publicHalf: []),
            Pkcs8(Ed25519Oid, Octets(Seed[..31])),
            Pkcs8(Ed25519Oid, Octets([.. Seed, 0])),
            Pkcs8(Ed25519Oid, [.. Octets(Seed), 0]),
            Pkcs8(Ed25519Oid, Seed),
            Pkcs8(Ed25519Oid, Octets(Seed), version: 2),
            [.. Pkcs8(Ed25519Oid, Octets(Seed)), 0],
            []
        );
    }

    // The key 1 has the curve's base point for its public half. The shortest and a needlessly long form of the number are read
    // alike.
    [Theory]
    [InlineData(NistP256Oid, 32, BaseP256)]
    [InlineData(NistP384Oid, 48, BaseP384)]
    [InlineData(NistP521Oid, 66, BaseP521)]
    public void A_public_half_that_is_missing_is_derived(string curve, int size, string point)
    {
        foreach (byte[] one in new byte[][] { [1], [.. new byte[size - 1], 1], [.. new byte[size + 7], 1] })
        {
            using SshPrivateKey key = Read(Pkcs8(EcOid, Sec1(one), curve));
            Assert.Equal("04" + point, Convert.ToHexStringLower(key.PublicKey.Blob.Span[^(1 + (2 * size))..]));
        }
    }

    [Fact]
    public void The_halves_and_the_curves_of_an_ECDSA_key_have_to_belong_together()
    {
        byte[] d = Decode(P256Sec1).AsSpan(7, 32).ToArray();
        byte[] point = PointOf(OpenSshKeyFileTests.P256Public, 32);
        byte[] otherPoint = [4, .. Convert.FromHexString(BaseP256)];
        using SshPrivateKey key = Read(Pkcs8(EcOid, Sec1(d, NistP256Oid, point), NistP256Oid, publicHalf: point));
        Assert.Equal(OpenSshKeyFileTests.P256Public, key.PublicKey.ToString());

        AssertMalformed(
            Pkcs8(EcOid, Sec1(d, NistP256Oid, otherPoint), NistP256Oid),
            Pkcs8(EcOid, Sec1(d, NistP256Oid, point), NistP256Oid, publicHalf: otherPoint),
            Pkcs8(EcOid, Sec1(d, NistP384Oid), NistP256Oid),
            Pkcs8(EcOid, Sec1(d)),
            Pkcs8(EcOid, Sec1(d, publicHalf: []), NistP256Oid),
            Pkcs8(EcOid, Sec1(d, publicHalf: point[..^1]), NistP256Oid),
            Pkcs8(EcOid, Sec1(d, publicHalf: [2, .. point[1..33]]), NistP256Oid),
            // Windows takes this point for one that is left out.
            Pkcs8(EcOid, Sec1(d, publicHalf: [4, .. new byte[64]]), NistP256Oid),
            Pkcs8(EcOid, Sec1(d, publicHalf: [.. point[..^1], (byte)(point[^1] ^ 1)]), NistP256Oid),
            Pkcs8(EcOid, Sec1([1, .. d]), NistP256Oid),
            Pkcs8(EcOid, Sec1([]), NistP256Oid),
            Pkcs8(EcOid, Sec1([0]), NistP256Oid),
            Pkcs8(EcOid, [.. Sec1(d), 0], NistP256Oid)
        );
        AssertReason(SshKeyError.Malformed, Pem("EC PRIVATE KEY", Sec1(d)));
    }

    [Fact]
    public void The_numbers_of_an_RSA_key_have_to_belong_together()
    {
        // n, e, d, p, q, d mod (p - 1), d mod (q - 1), q^-1 mod p.
        BigInteger[] numbers = RsaNumbers();
        string publicKey = OpenSshKeyFileTests.Rsa1024Public;

        // The two exponents follow from the rest and are worked out from it, so wrong ones do no harm. One d is as good as
        // another when they differ by a common multiple of p - 1 and q - 1, and the programs that make keys take different ones.
        BigInteger common =
            (numbers[3] - 1) * (numbers[4] - 1) / BigInteger.GreatestCommonDivisor(numbers[3] - 1, numbers[4] - 1);
        byte[][] good =
        [
            Pkcs1(numbers),
            Pkcs1(With(numbers, 5, 5)),
            Pkcs1(With(numbers, 6, 0)),
            Pkcs1(With(numbers, 2, numbers[2] % common)),
            Pkcs1(With(numbers, 2, (numbers[2] % common) + common)),
        ];
        foreach (byte[] file in good)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(Bytes(Pem("RSA PRIVATE KEY", file)));
            Assert.Equal(publicKey, key.PublicKey.ToString());
            OpenSshKeyFileTests.AssertSigns(key, publicKey);
        }

        // Its first prime is a multiple of 3, and all the other numbers fit it, so only a signature shows it.
        BigInteger none = numbers[3] + 4;
        Assert.Equal(BigInteger.Zero, none % 3);
        BigInteger q = numbers[4];
        BigInteger d = Inverse(numbers[1], (none - 1) * (q - 1));
        BigInteger[] noPrime = [none * q, numbers[1], d, none, q, d % (none - 1), d % (q - 1), Inverse(q, none)];

        // Windows would take those of them whose public half and primes are right.
        BigInteger power = BigInteger.Pow(2, 1_100);
        byte[][] malformed =
        [
            Pkcs1(With(numbers, 0, numbers[0] + 2)),
            Pkcs1(With(numbers, 0, -numbers[0])),
            // The right bytes without the zero in front of them, which makes the number negative.
            Pkcs1(With(numbers, 0, numbers[0] - BigInteger.Pow(2, 1_024))),
            Pkcs1(With(numbers, 1, 1)),
            Pkcs1(With(numbers, 1, 65_539)),
            Pkcs1(With(numbers, 2, numbers[2] + 2)),
            Pkcs1(With(numbers, 2, numbers[2] + power)),
            Pkcs1(With(numbers, 2, -1)),
            Pkcs1(With(numbers, 3, 0)),
            Pkcs1(With(numbers, 3, 1)),
            Pkcs1(With(numbers, 3, numbers[3] + 1)),
            Pkcs1(With(numbers, 3, numbers[3] + power)),
            Pkcs1(With(numbers, 4, numbers[4] - 1)),
            Pkcs1(With(numbers, 7, numbers[7] + 1)),
            Pkcs1(With(numbers, 7, 0)),
            Pkcs1(With(numbers, 7, numbers[7] + power)),
            Pkcs1(noPrime),
            Pkcs1(numbers[..7]),
            Pkcs1([.. numbers, 1]),
            Pkcs1(numbers, version: 2),
            [.. Pkcs1(numbers), 0],
        ];
        List<string> wrong = [];
        for (int i = 0; i < malformed.Length; i++)
        {
            byte[] file = Bytes(Pem("RSA PRIVATE KEY", malformed[i]));
            Exception? error = Record.Exception(() => SshPrivateKey.Parse(file).Dispose());
            if (error is not SshKeyException { Reason: SshKeyError.Malformed })
            {
                wrong.Add($"row {i}: {error?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        AssertReason(SshKeyError.TooSmall, Pem("RSA PRIVATE KEY", Pkcs1(With(numbers, 0, BigInteger.Pow(2, 512) + 1))));
        byte[] tooLarge = Pkcs1(With(numbers, 0, BigInteger.Pow(2, 16_384) + 1));

        // The arithmetic takes minutes for the numbers that a file has room for. No buffer is made for one of them, only that for
        // the decoded file.
        List<byte[]> buffers = [];
        SecretBuffer.CreatedForTests = buffers.Add;
        try
        {
            AssertReason(SshKeyError.TooLarge, Pem("RSA PRIVATE KEY", tooLarge));
        }
        finally
        {
            SecretBuffer.CreatedForTests = null;
        }

        Assert.Single(buffers);
    }

    [Fact]
    public void A_public_half_beside_an_RSA_key_has_to_be_its_own()
    {
        BigInteger[] numbers = RsaNumbers();
        using SshPrivateKey key = Read(Pkcs8(RsaOid, Pkcs1(numbers), publicHalf: Sequence(numbers[0], numbers[1])));
        Assert.Equal(OpenSshKeyFileTests.Rsa1024Public, key.PublicKey.ToString());
        AssertMalformed(
            Pkcs8(RsaOid, Pkcs1(numbers), publicHalf: Sequence(numbers[0] + 2, numbers[1])),
            Pkcs8(RsaOid, Pkcs1(numbers), publicHalf: Sequence(numbers[0], 3)),
            Pkcs8(RsaOid, Pkcs1(numbers), publicHalf: Sequence(numbers[0], numbers[1], 1)),
            Pkcs8(RsaOid, Pkcs1(numbers), publicHalf: [5])
        );
    }

    // A writer of keys could put these there without changing the key.
    [Fact]
    public void A_structure_that_holds_more_or_other_than_it_may_is_malformed()
    {
        const string Ec = "EC PRIVATE KEY";
        const string Any = "PRIVATE KEY";
        byte[] zero = Der(2, [0]);
        byte[] one = Der(2, [1]);
        byte[] d = Der(4, Decode(P256Sec1)[7..39]);
        byte[] point = PointOf(OpenSshKeyFileTests.P256Public, 32);
        byte[] half = Der(0xA1, Der(3, [0], point));
        byte[] curve = Oid(NistP256Oid);
        byte[] named = Der(0xA0, curve);
        byte[] more = Der(5);
        (string What, string Label, byte[] Structure)[] rows =
        [
            ("SEC 1 of version 0", Ec, Der(0x30, zero, d, named, half)),
            ("SEC 1 of version 2", Ec, Der(0x30, Der(2, [2]), d, named, half)),
            ("SEC 1, more behind the curve", Ec, Der(0x30, one, d, Der(0xA0, curve, more), half)),
            ("SEC 1, more behind the point", Ec, Der(0x30, one, d, named, Der(0xA1, Der(3, [0], point), more))),
            ("SEC 1, a point with two unused bits", Ec, Der(0x30, one, d, named, Der(0xA1, Der(3, [2], point)))),
            ("SEC 1, more at the end", Ec, Der(0x30, one, d, named, half, more)),
            (
                "PKCS#8, more behind the curve",
                Any,
                Der(0x30, zero, Der(0x30, Oid(EcOid), curve, more), Der(4, Der(0x30, one, d)))
            ),
            ("PKCS#8, more at the end", Any, Der(0x30, zero, Der(0x30, Oid(Ed25519Oid)), Der(4, Der(4, Seed)), more)),
        ];
        List<string> wrong = [];
        foreach ((string what, string label, byte[] structure) in rows)
        {
            Exception? error = Record.Exception(() => SshPrivateKey.Parse(Bytes(Pem(label, structure))).Dispose());
            if (error is not SshKeyException { Reason: SshKeyError.Malformed })
            {
                wrong.Add($"{what}: {error?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        (string Label, byte[] Structure, string PublicKey)[] good =
        [
            (Ec, Der(0x30, one, d, named, half), OpenSshKeyFileTests.P256Public),
            (Any, Der(0x30, zero, Der(0x30, Oid(EcOid), curve), Der(4, Der(0x30, one, d))), OpenSshKeyFileTests.P256Public),
            (Any, Der(0x30, zero, Der(0x30, Oid(Ed25519Oid)), Der(4, Der(4, Seed))), OpenSshKeyFileTests.Ed25519Public),
        ];
        foreach ((string label, byte[] structure, string publicKey) in good)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(Bytes(Pem(label, structure)));
            Assert.Equal(publicKey, key.PublicKey.ToString());
        }
    }

    // Every length but the whole one, in the form with the most parts.
    [Fact]
    public void A_structure_cut_anywhere_is_malformed()
    {
        byte[] content = Decode(P256Pkcs8);
        for (int length = 0; length < content.Length; length++)
        {
            AssertReason(SshKeyError.Malformed, Pem("PRIVATE KEY", content[..length]));
        }

        byte[] encrypted = Decode(Ed25519Pkcs8Locked);
        for (int length = 0; length < encrypted.Length; length++)
        {
            AssertReason(
                SshKeyError.Malformed,
                Pem("ENCRYPTED PRIVATE KEY", encrypted[..length]),
                OpenSshKeyFileTests.Passphrase
            );
        }
    }

    private static byte[] Bytes(string text) => OpenSshKeyFileTests.Bytes(text);

    private static byte[] Decode(string file) => Convert.FromBase64String(file[PemEncoding.Find(file).Base64Data]);

    private static string Pem(string label, byte[] content) => PemEncoding.WriteString(label, content);

    private static SshPrivateKey Read(byte[] pkcs8) => SshPrivateKey.Parse(Bytes(Pem("PRIVATE KEY", pkcs8)));

    private static SshKeyException Refusal(string file, string? passphrase = null)
    {
        using RemoteSecret? secret = passphrase is null ? null : RemoteSecret.FromText(passphrase);
        return Assert.Throws<SshKeyException>(() => SshPrivateKey.Parse(Bytes(file), secret).Dispose());
    }

    private static void AssertReason(SshKeyError reason, string file, string? passphrase = null)
    {
        SshKeyException error = Refusal(file, passphrase);
        if (error.Reason != reason)
        {
            Assert.Fail($"{reason} was expected and not {error}\nfor\n{file}");
        }
    }

    private static void AssertMalformed(params byte[][] files)
    {
        foreach (byte[] file in files)
        {
            AssertReason(SshKeyError.Malformed, Pem("PRIVATE KEY", file));
        }
    }

    // PrivateKeyInfo, or OneAsymmetricKey when it is given a public half (RFC 5958 section 2).
    private static byte[] Pkcs8(string type, byte[] key, string? curve = null, int version = 0, byte[]? publicHalf = null)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(version);
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(type);
                if (curve is not null)
                {
                    writer.WriteObjectIdentifier(curve);
                }
            }

            writer.WriteOctetString(key);
            if (publicHalf is not null)
            {
                writer.WriteBitString(publicHalf, 0, Tag1);
            }
        }

        return writer.Encode();
    }

    // ECPrivateKey (RFC 5915 section 3).
    private static byte[] Sec1(byte[] d, string? curve = null, byte[]? publicHalf = null)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(1);
            writer.WriteOctetString(d);
            if (curve is not null)
            {
                using (writer.PushSequence(Tag0))
                {
                    writer.WriteObjectIdentifier(curve);
                }
            }

            if (publicHalf is not null)
            {
                using (writer.PushSequence(Tag1))
                {
                    writer.WriteBitString(publicHalf);
                }
            }
        }

        return writer.Encode();
    }

    // RSAPrivateKey (RFC 8017 appendix A.1.2).
    private static byte[] Pkcs1(BigInteger[] numbers, int version = 0) => Sequence([version, .. numbers]);

    private static byte[] Sequence(params BigInteger[] numbers)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            foreach (BigInteger number in numbers)
            {
                writer.WriteInteger(number);
            }
        }

        return writer.Encode();
    }

    private static byte[] Octets(byte[] value)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.WriteOctetString(value);
        return writer.Encode();
    }

    // The numbers of the RSA key above, without the version.
    private static BigInteger[] RsaNumbers()
    {
        AsnReader key = new AsnReader(Decode(RsaPkcs1), AsnEncodingRules.DER).ReadSequence();
        List<BigInteger> numbers = [];
        while (key.HasData)
        {
            numbers.Add(key.ReadInteger());
        }

        return [.. numbers.Skip(1)];
    }

    private static BigInteger[] With(BigInteger[] numbers, int index, BigInteger value)
    {
        BigInteger[] changed = [.. numbers];
        changed[index] = value;
        return changed;
    }

    // The number that times `value` leaves 1 when it is divided by `modulus`, found by Euclid's algorithm.
    private static BigInteger Inverse(BigInteger value, BigInteger modulus)
    {
        (BigInteger rest, BigInteger nextRest) = (modulus, value % modulus);
        (BigInteger times, BigInteger nextTimes) = (0, 1);
        while (nextRest != 0)
        {
            BigInteger quotient = rest / nextRest;
            (rest, nextRest) = (nextRest, rest - (quotient * nextRest));
            (times, nextTimes) = (nextTimes, times - (quotient * nextTimes));
        }

        Assert.Equal(BigInteger.One, rest);
        return times < 0 ? times + modulus : times;
    }

    // An element of DER by hand: its tag, its length and what it holds, which is less than 256 bytes.
    private static byte[] Der(byte tag, params byte[][] parts)
    {
        byte[] content = [.. parts.SelectMany(part => part)];
        byte length = checked((byte)content.Length);
        return length < 0x80 ? [tag, length, .. content] : [tag, 0x81, length, .. content];
    }

    private static byte[] Oid(string value)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.WriteObjectIdentifier(value);
        return writer.Encode();
    }

    private static byte[] PointOf(string publicKey, int size) =>
        SshPublicKey.Parse(publicKey).Blob.Span[^(1 + (2 * size))..].ToArray();

    // An EncryptedPrivateKeyInfo under PBES2 with HMAC-SHA-256 and AES-256 (RFC 8018 appendix A), whose data is noise.
    private static string Pbes2(
        BigInteger? iterations = null,
        int salt = 16,
        BigInteger? keyLength = null,
        int iv = 16,
        int data = 32,
        byte[]? hmacParameters = null
    ) => Pbes2(new byte[salt], iterations ?? 1_000, keyLength, new byte[iv], new byte[data], hmacParameters);

    // The parameters of the HMAC are NULL when they are not given, and left out when they are empty.
    private static string Pbes2(
        byte[] salt,
        BigInteger iterations,
        BigInteger? keyLength,
        byte[] iv,
        byte[] data,
        byte[]? hmacParameters = null
    )
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.2.840.113549.1.5.13");
                using (writer.PushSequence())
                {
                    using (writer.PushSequence())
                    {
                        writer.WriteObjectIdentifier(Pbkdf2Oid);
                        using (writer.PushSequence())
                        {
                            writer.WriteOctetString(salt);
                            writer.WriteInteger(iterations);
                            if (keyLength is { } length)
                            {
                                writer.WriteInteger(length);
                            }

                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier(HmacSha256Oid);
                                if (hmacParameters is null)
                                {
                                    writer.WriteNull();
                                }
                                else if (hmacParameters.Length > 0)
                                {
                                    writer.WriteEncodedValue(hmacParameters);
                                }
                            }
                        }
                    }

                    using (writer.PushSequence())
                    {
                        writer.WriteObjectIdentifier(Aes256CbcOid);
                        writer.WriteOctetString(iv);
                    }
                }
            }

            writer.WriteOctetString(data);
        }

        return Pem("ENCRYPTED PRIVATE KEY", writer.Encode());
    }

    // The same with a structure inside that the passphrase opens.
    private static string Encrypt(byte[] content, string passphrase)
    {
        byte[] salt = Encoding.ASCII.GetBytes("a salt of a test");
        byte[] iv = Encoding.ASCII.GetBytes("an IV, 16 bytes.");
        using Aes aes = Aes.Create();
        aes.SetKey(Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 10, HashAlgorithmName.SHA256, 32));
        return Pbes2(salt, 10, null, iv, aes.EncryptCbc(content, iv));
    }

    internal const string Ed25519Pkcs8 = """
        -----BEGIN PRIVATE KEY-----
        MC4CAQAwBQYDK2VwBCIEIMKH1oyShqpEd/BVW/BETcYYdnAfJMgRDxmh/NQs6b/f
        -----END PRIVATE KEY-----
        """;

    internal const string Ed25519Pkcs8Locked = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGjMF8GCSqGSIb3DQEFDTBSMDEGCSqGSIb3DQEFDDAkBBB6lDWAdP9mDVxzJXke
        72zvAgIIADAMBggqhkiG9w0CCQUAMB0GCWCGSAFlAwQBAgQQmTB0xdeJ3npwpX8U
        os6HrwRAifM0qtBVWfIZKM3ijXefFMwtJX1rPmCk87gMkNk/otMYamgUSy6JkbDU
        /0MUzb8+/gqY9WdvBxYWdobK7iZxcA==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Ed25519Sha1Aes128 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGVMFEGCSqGSIb3DQEFDTBEMCMGCSqGSIb3DQEFDDAWBBDZV/QlwVzw0mcwZqyn
        11v2AgID6DAdBglghkgBZQMEAQIEEDAjr0J2RVxPGH7Q+tDnvvsEQG+C+HsNqN/x
        gdR1DCaEDzeFD7KYwVw2sp6859tWA0MxvfkXRpaKNqtmqnZeL4i3TbMJfHLV8y8y
        eVwe1tQ0K9E=
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Ed25519Sha256Aes192 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGjMF8GCSqGSIb3DQEFDTBSMDEGCSqGSIb3DQEFDDAkBBCUzLKSVAmyJhG7ZGap
        uzHHAgID6DAMBggqhkiG9w0CCQUAMB0GCWCGSAFlAwQBFgQQ/VOZjwMxuNiS3QHZ
        qyzbmQRAPy7Be6JSGciQV9Fwy+/wpKTWgYQRFyDPzgt3AF/zsLMlKBN7RJr+pcpc
        wAJSX/zQrNbkG+q6daCQvIs9TCxrlQ==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Ed25519Sha384Aes256 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGjMF8GCSqGSIb3DQEFDTBSMDEGCSqGSIb3DQEFDDAkBBDDNOKGLFrlS/5gqFfZ
        3YQwAgID6DAMBggqhkiG9w0CCgUAMB0GCWCGSAFlAwQBKgQQiGull+1iiNuYLyej
        LsIPfQRAjqS4Tg8xN+v18+urmbNskyBTLPkdyH64Pv8TvqyOx1i1BQWSj2oR2zfl
        KsW6zkw69mAa0s2WT8YicQb2BcQurA==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Ed25519Sha512Aes256 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGjMF8GCSqGSIb3DQEFDTBSMDEGCSqGSIb3DQEFDDAkBBAzBSG1BCFPF4i4+KGV
        NciJAgID6DAMBggqhkiG9w0CCwUAMB0GCWCGSAFlAwQBKgQQFmx6fPiIWsz3yfjQ
        npBGSQRAUa4yXW4Y4sl5sYFs7veH6F+r5rd805IFycwl0ELYu/YsdEBYFYc8teL9
        CnXGDMjKSoTn0ttoGkGjPPNwhS3gxQ==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string P256Pkcs8 = """
        -----BEGIN PRIVATE KEY-----
        MIGHAgEAMBMGByqGSM49AgEGCCqGSM49AwEHBG0wawIBAQQgSP3f5cC22RtIPpUs
        ywKdgIKtCYu4Vok7aT+WgvXPn/GhRANCAARz7dem8JmiuEGjp4QSKyo+g7Y3B4Oe
        yu6DZxjvnxXq9YSbT7lOs1AF0Ekow5b8N73+3JSVDEh/1UqZTJT6bw8k
        -----END PRIVATE KEY-----
        """;

    internal const string P384Pkcs8 = """
        -----BEGIN PRIVATE KEY-----
        MIG2AgEAMBAGByqGSM49AgEGBSuBBAAiBIGeMIGbAgEBBDARGTF1dZtPyDEM09We
        txZ5BeUNoShNHP9po76rGyE7PVeHHxuuFMoaNiyzxDv1fe2hZANiAATaZRiUS+nn
        ItX+QGfbnasjtm4D9E+RTh6zf1FgSi431vOi+mxeVlC14h9HmiH9/Y5Sv+GesMkU
        Q6YXxRegKTOys1nvR6x45iWdeXzV14WxcyHrLy1Fl/Oh/UqNMAgrthY=
        -----END PRIVATE KEY-----
        """;

    internal const string P521Pkcs8 = """
        -----BEGIN PRIVATE KEY-----
        MIHuAgEAMBAGByqGSM49AgEGBSuBBAAjBIHWMIHTAgEBBEIBUmnnKRDCctWZ3+4Z
        5t+rVhYNxdLvhP/XRMfedCPTBWKIIZ/P6GKe0sjLC9nPGy3PzFhIwXiQeqNjktxx
        /OJquoihgYkDgYYABAGmLeNUHFaXBEdrx/0clKjKuWcYdvbp7Y8OTo63QYc8RHQu
        ZsP3CtgIg7b36W56URRK8O22/AhnvGSBZEdTsHkzuQCggHZXw19NoaUX1Nh9bwof
        8a3J7NVctsxNJibpHvtRbReZrutkee05ZjsG6iNsbWGskUurC1rGRVSShWb+Us5Z
        /A==
        -----END PRIVATE KEY-----
        """;

    internal const string P256Pkcs8NoPublic = """
        -----BEGIN PRIVATE KEY-----
        MEECAQAwEwYHKoZIzj0CAQYIKoZIzj0DAQcEJzAlAgEBBCBI/d/lwLbZG0g+lSzL
        Ap2Agq0Ji7hWiTtpP5aC9c+f8Q==
        -----END PRIVATE KEY-----
        """;

    internal const string P256Sec1 = """
        -----BEGIN EC PRIVATE KEY-----
        MHcCAQEEIEj93+XAttkbSD6VLMsCnYCCrQmLuFaJO2k/loL1z5/xoAoGCCqGSM49
        AwEHoUQDQgAEc+3XpvCZorhBo6eEEisqPoO2NweDnsrug2cY758V6vWEm0+5TrNQ
        BdBJKMOW/De9/tyUlQxIf9VKmUyU+m8PJA==
        -----END EC PRIVATE KEY-----
        """;

    internal const string P384Sec1 = """
        -----BEGIN EC PRIVATE KEY-----
        MIGkAgEBBDARGTF1dZtPyDEM09WetxZ5BeUNoShNHP9po76rGyE7PVeHHxuuFMoa
        NiyzxDv1fe2gBwYFK4EEACKhZANiAATaZRiUS+nnItX+QGfbnasjtm4D9E+RTh6z
        f1FgSi431vOi+mxeVlC14h9HmiH9/Y5Sv+GesMkUQ6YXxRegKTOys1nvR6x45iWd
        eXzV14WxcyHrLy1Fl/Oh/UqNMAgrthY=
        -----END EC PRIVATE KEY-----
        """;

    internal const string P521Sec1 = """
        -----BEGIN EC PRIVATE KEY-----
        MIHcAgEBBEIBUmnnKRDCctWZ3+4Z5t+rVhYNxdLvhP/XRMfedCPTBWKIIZ/P6GKe
        0sjLC9nPGy3PzFhIwXiQeqNjktxx/OJquoigBwYFK4EEACOhgYkDgYYABAGmLeNU
        HFaXBEdrx/0clKjKuWcYdvbp7Y8OTo63QYc8RHQuZsP3CtgIg7b36W56URRK8O22
        /AhnvGSBZEdTsHkzuQCggHZXw19NoaUX1Nh9bwof8a3J7NVctsxNJibpHvtRbReZ
        rutkee05ZjsG6iNsbWGskUurC1rGRVSShWb+Us5Z/A==
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Sec1NoPublic = """
        -----BEGIN EC PRIVATE KEY-----
        MDECAQEEIEj93+XAttkbSD6VLMsCnYCCrQmLuFaJO2k/loL1z5/xoAoGCCqGSM49
        AwEH
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Sec1Locked = """
        -----BEGIN EC PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: AES-128-CBC,6FD95441B0D9B8A38C7F815849974B3F

        l+6i/WJhbRpPMuYpHi4rO5Wop78qNlRD4Vwjmmfka/K0Tar0ilQX5l/t9rm2A/MG
        +y1nzTpUOUklzBfOZJ75yPwSqC4diAMRBGXq/+oro8RfJCuLroSBCSYSXZVP3p/c
        YFD6k/RSLgHwwQGQBZJfpN6bTuhXKDvEDHYDik/Cexs=
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Sec1Aes192 = """
        -----BEGIN EC PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: AES-192-CBC,069296FE58A04F41B687B2E9B1219EB2

        Cz/rwxVVg9Go/KL8KuZbh/3cIIw59y9hmYmUL9dyzeM9Ziwokr+8NQcFnqN1dR2E
        GlzKMzpZn/qb4b2Ak8PKpFVUeeqhqOeT94+O7udIOgnLMexZ8lTt2q4I0I+ORUAe
        NlEo2qBRuVDNSHwp6UZIYl/cCYypOCxSCn0YrJa97Uw=
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Sec1Aes256 = """
        -----BEGIN EC PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: AES-256-CBC,CE88F7F472E15AA0FBE4FFC04671D8C3

        J4QcOQqoc8jHiXRQUJi0ExAUcUiF864w/psAPkh5KgFvpaM++Ir5X64W3oN3UOMK
        2gPHF5qFozOeRzpHu6sJW9/zo4EVFJFYthqTD2AJOZKXgOVKKnSG4gNTRsK/asLE
        YWMFUzWU8nHLL1wTEegs92lTxtT3hRf8ZzpQKR0zENs=
        -----END EC PRIVATE KEY-----
        """;

    internal const string RsaPkcs1 = """
        -----BEGIN RSA PRIVATE KEY-----
        MIICXQIBAAKBgQD1cPuUnHwWtOfp+kNcpq2pozutORm/QXIH4lA4Y/S0EvotE3G6
        sM/uH376ajEUSCZS6wCFs3TmSvDqgz4r5kqO7sQPyE07I9dtP8Cd41KqDPuwoIAo
        xxAqYDAngfNKSAZmiNjkOm7PDZa57H6lUAjBn95wsKU/tq+1TvdeF6ekJwIDAQAB
        AoGBAMKwIU9rpV6Zl1BYrLBEooJqMb8hCRRVhG9OjFV+rC9e0kWJI/Bzqiv3ndBj
        BZVR+dxR/rMPe43lKh7LhjhqTv5uGoSSwvdZWVEJr3DcDLvHvlQfTeLlK7tH72UE
        VJXGu9mo0roLPLxrgy3p3EKRMesupYar3skY/SyQcG+u06gxAkEA/wO4nKvmDQBc
        TXEvPEuNVi2zeuspJmCNiJL0Dk0ohQFk1JtBkGRTfoRscAgRsGoHTdgo+7jdIV56
        7KXOp/drqQJBAPZjyoU+WXSoiaLXYA8KQ8IRAcrbo7TsLoe8QpD++WYnvLkrFJ9I
        MXayfBEadjoZYCAdvmelWrNESecueP+8808CQQC+8VtWvANp8r4qIjh7DhsKzvdX
        byMFoD/5ZgclejJ/vHZyFrn10pkN3zuOeww7qnhDmjm9mULBzIuAC/p7m+/ZAkA9
        6oPZCfsG4td7kW31OZofaZCuvpUcAQIMYBXGRBy+PBwj2BydjlHHx0CAN8sf/IJ4
        b6EKgLYTOITt0HLdqUjnAkAF3czj7S3zjmssGDS2QohwCrbKHvBnuKRDbezVJRPj
        /5a6ww5A7IgxBFwp+P59AYXGOFSzgm8nLS+bziCWsjCl
        -----END RSA PRIVATE KEY-----
        """;

    internal const string RsaPkcs1Locked = """
        -----BEGIN RSA PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: AES-128-CBC,343FCA9F5D42C028215227B89E2ED947

        17VfD4Zn4mHoPOyya15MLraU0z82OUlXFx4gRHrUSUlLZ4kLLRuIAlQSmly5l1Ot
        HAGVFANg529MxxIJCNAibIZZcc3P3Tt/dFJ35rcrrhoSpOVpZv2UFdEEPypiB3+L
        jpFMbgCSzdPyOa9dwr5GbOS8GOJ/rj5wmRiKHvGkmWgA8IqcA8AOGIb0Yp0MIdVM
        a2eJIYDPmLA8N+GCEz4ZS6APOKFeiQomTyB3kbya4BZUy7axGdzHcZuMwPXJj8dq
        DElwoY8Dr0Q/FPqlKC0UEMLSyT7xwvMFpbjUAQGjuGNIwGWa+IeF2tDRolm2p5zO
        cQqqa/MBre/6AORqMJRYVkxj6AGTj/77ZLC6CSotkqsVUfZitZ1xNVaLX/Ai1DCD
        t0V0Pjik2olZTHTjphlOWDTKbhveFcuM8hY4v9op7FMnFXmRpEgvyoSnlLZH+8EU
        ku5ji5U3cvphba78CRwHz/fyA3R+SHUw8fokly1CHVDKTkqGngYHFzmjMBwRStCG
        ZB32LzyB3KcdUlIf20dlvsNDUM1H77N7/2ifdc3RD9MCjuzEJoGmJlRU4kSQ3fYo
        9ydKjZZvJ0EpiqyjG+Bwt/29dR5Z72n4UsnnyqQvqCaB6y4pAjaoyAqUXQlIKdQ8
        OvLEMXTbikW3qLagB0YekpY0CDSVzC3vLl+jrmT6vnKpB/qe9ZRmyHkcpQ8xE50F
        ojBd6ndryRvFG9xlW4AqiGfOu+rcVTY9gd/9/lD4a2MjXY68Fg4BXKahBwiE6/3w
        tQ0KeBaDbE/Ozdx7I9pv6FKsSEhFoL/nmsvGf0Hy8uwsBfxNYig0ra8YyqEgQHOp
        -----END RSA PRIVATE KEY-----
        """;

    internal const string RsaPkcs8 = """
        -----BEGIN PRIVATE KEY-----
        MIICdwIBADANBgkqhkiG9w0BAQEFAASCAmEwggJdAgEAAoGBAPVw+5ScfBa05+n6
        Q1ymramjO605Gb9BcgfiUDhj9LQS+i0Tcbqwz+4ffvpqMRRIJlLrAIWzdOZK8OqD
        PivmSo7uxA/ITTsj120/wJ3jUqoM+7CggCjHECpgMCeB80pIBmaI2OQ6bs8Nlrns
        fqVQCMGf3nCwpT+2r7VO914Xp6QnAgMBAAECgYEAwrAhT2ulXpmXUFissESigmox
        vyEJFFWEb06MVX6sL17SRYkj8HOqK/ed0GMFlVH53FH+sw97jeUqHsuGOGpO/m4a
        hJLC91lZUQmvcNwMu8e+VB9N4uUru0fvZQRUlca72ajSugs8vGuDLencQpEx6y6l
        hqveyRj9LJBwb67TqDECQQD/A7icq+YNAFxNcS88S41WLbN66ykmYI2IkvQOTSiF
        AWTUm0GQZFN+hGxwCBGwagdN2Cj7uN0hXnrspc6n92upAkEA9mPKhT5ZdKiJotdg
        DwpDwhEBytujtOwuh7xCkP75Zie8uSsUn0gxdrJ8ERp2OhlgIB2+Z6Vas0RJ5y54
        /7zzTwJBAL7xW1a8A2nyvioiOHsOGwrO91dvIwWgP/lmByV6Mn+8dnIWufXSmQ3f
        O457DDuqeEOaOb2ZQsHMi4AL+nub79kCQD3qg9kJ+wbi13uRbfU5mh9pkK6+lRwB
        AgxgFcZEHL48HCPYHJ2OUcfHQIA3yx/8gnhvoQqAthM4hO3Qct2pSOcCQAXdzOPt
        LfOOaywYNLZCiHAKtsoe8Ge4pENt7NUlE+P/lrrDDkDsiDEEXCn4/n0BhcY4VLOC
        byctL5vOIJayMKU=
        -----END PRIVATE KEY-----
        """;

    internal const string RsaPkcs8Locked = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIIC5TBfBgkqhkiG9w0BBQ0wUjAxBgkqhkiG9w0BBQwwJAQQv+BVU6qcWH8Xa1ib
        7JL2mwICCAAwDAYIKoZIhvcNAgkFADAdBglghkgBZQMEAQIEED7o4J85ZQ+7ZEh4
        D27Fzq8EggKAzj0RiHP7IPjY+sKXkAdwwADngpwsekae1hRj5ihj2f8tt6EemVa8
        WaiazI18zYIH2nmf31+qN6t//J9jNddUuqCKdMCXmQLiLYDNdWWDYcYnquwphr72
        XhUWOYLJ25EenwefkbaPkBGOSgcxwDYNWyggWod8PuD8K07hzDPL4lcr7/liEnDR
        k2Sn2Y2gdiP1o8DUj761LQeA98WvdEMigsVJ5kF3UWfnYmhYjsOKmHms59gJ3orC
        b+lQIobqnMDQh6Cd2DGZHyqdsnqFj8NgvBdIzkKrDFLHfFaQXzKbAHO8pxX+/FHx
        pBqnGmQQrVveis+7I3CS+gdJyO7vt9Xk3Mh/T6QUfqrtcvW5BQ0WU0i5MWg+evL1
        0wgxybZwbWMMhozQUGs9X1inDfCAQrmx6qu3xLnBGVFTU0/h1NwtkDtiLQN0tScG
        Fiye1FMHMbi2DO+ZicHANpvG2Pj1/+o4bydN4dz+pSScStEnQoGGT1jO4zj1WyI5
        fDa0oOonqq2e3jutM4yYLsF1u/3H6LEBx4jFjnLTY14XVeUmY7+d3enKhs5xFQtz
        IxPCuSRdelG1+kez4SdRKtdkCWK18DBXrwV7G4801Sm/dtRqPxlsPpZ/T+nWnEjt
        KSXhV/gEtlMo4HgaIHTyFCEwhI82Hb1t26HNKGNB6iWdNFaCo1M7MpQAVnvCWzoB
        +Z87tu5Lhl/rZ5s5fBX6nRiJBe8Zln556JJOmdLFIPgbBXdwrE8/+G99wIor6kfJ
        x4EnDfrFoqkcsNWZFSitR3SOnfMg5Ums6TjsmBwD1/ntxcFRyIDPO7dMt6f5lBQV
        lsBhvek1fWOlHXvc9TopDyi+zL14hL6gjw==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string PbeMd5Des = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MFcwGwYJKoZIhvcNAQUDMA4ECJO4z9tKXiJTAgID6AQ4ESboGffAOLEbZ5FZdfc2
        kzDcB0MbJVu3MwCC9qGbY3rTRmFqAl6bvMUYkEO0epJULnNCWk3SapQ=
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string PbeSha1TripleDes = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MFgwHAYKKoZIhvcNAQwBAzAOBAiRej6PlzC6aQICA+gEOHRmDp2I7kb/Z6+SrHjP
        jFsT9PwzDz7ltJhLK4WEoiN5dX2qtmZmUs/ssxV+ajWB1ZtSn2Edic2d
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string PbeSha1Rc2 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MFgwHAYKKoZIhvcNAQwBBjAOBAgDgvzgGHq0RgICA+gEOCB2b7UGHBkWeuNW/D3a
        ROwL11MPdqrXRaod71nN5o4haD0cGaiyJ/UnJSSj3zIIGpgHqp/N8Qsh
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Pbes2Scrypt = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGbMFcGCSqGSIb3DQEFDTBKMCkGCSsGAQQB2kcECzAcBBBi7xGGJVIfqsgLuafY
        t1AuAgIEAAIBCAIBATAdBglghkgBZQMEASoEEIM6WLtPH/PNWVDtNhEHfLUEQHnt
        8MRFxRF3etsY59y/o8KF0QB28xZ92xL8/JTmPJC9c5cp0B3HXQLKyfa19ecJ4nI1
        Rg/+f97+cC1+yTGyaIE=
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Pbes2TripleDes = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGSMFYGCSqGSIb3DQEFDTBJMDEGCSqGSIb3DQEFDDAkBBAIdloNA+X5wTBw3V2P
        V5EnAgID6DAMBggqhkiG9w0CCQUAMBQGCCqGSIb3DQMHBAjOLsHawdbnSQQ4u67k
        rk/XS0rPWY6gCBVxs7HpvjuJqPM7MSrQ40OGg+uGRduup2GHY8oTADtNzbWNBlmb
        GpDH5RA=
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string Pbes2Sha224 = """
        -----BEGIN ENCRYPTED PRIVATE KEY-----
        MIGjMF8GCSqGSIb3DQEFDTBSMDEGCSqGSIb3DQEFDDAkBBBNL/Z469vX9Eq7CdQj
        EbVWAgID6DAMBggqhkiG9w0CCAUAMB0GCWCGSAFlAwQBKgQQVQhDddmJ4velFM+P
        XNchSQRAEyH50his2VOjh7vaPJONJdAbwF+eDumuzMVsEgbvKTLoQ73g/8BAs4vN
        VFok2KpvAWUI52eh7tO55WsJunrXGQ==
        -----END ENCRYPTED PRIVATE KEY-----
        """;

    internal const string P256Sec1TripleDes = """
        -----BEGIN EC PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: DES-EDE3-CBC,10932AACDB36DBB7

        mVZXEHgbqqXjMUpC3tD1YFOKSpOSWU6KUqg29gIznFN4/5qfGVEnqDs+J7MgY4iU
        UdmQkBshz10+duzbMfXxAD+7HV432iPbnPIot66F7Z7oM7H1Sg6Zainu12+k/1O1
        mBSZ7NqZ61Mg3Re9P/4G7A4CcYktNJVaYOye2Gz65co=
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Sec1Camellia = """
        -----BEGIN EC PRIVATE KEY-----
        Proc-Type: 4,ENCRYPTED
        DEK-Info: CAMELLIA-256-CBC,780049C925A12E6C9CAA4E963483125E

        XEqOwM59vXl/27FQFad2fuOxl+T8qRAf5mxMV/ekDvCCRyRkAgAp9X7X8tYwHTRF
        igfJXT4kq3UDuoQIrJ/E65A01Mzm5sCKx57Wdnfc4v/xhTWBJniRClQYtbsNmm46
        hi+N4lhvKmq8j0Er1gZ+PRUSHmLTFjVnd/jBAQBGc9k=
        -----END EC PRIVATE KEY-----
        """;

    internal const string P256Explicit = """
        -----BEGIN EC PRIVATE KEY-----
        MIIBaAIBAQQgSP3f5cC22RtIPpUsywKdgIKtCYu4Vok7aT+WgvXPn/GggfowgfcC
        AQEwLAYHKoZIzj0BAQIhAP////8AAAABAAAAAAAAAAAAAAAA////////////////
        MFsEIP////8AAAABAAAAAAAAAAAAAAAA///////////////8BCBaxjXYqjqT57Pr
        vVV2mIa8ZR0GsMxTsPY7zjw+J9JgSwMVAMSdNgiG5wSTamZ44ROdJreBn36QBEEE
        axfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpZP40Li/hp/m47n60p8D54W
        K84zV2sxXs7LtkBoN79R9QIhAP////8AAAAA//////////+85vqtpxeehPO5ysL8
        YyVRAgEBoUQDQgAEc+3XpvCZorhBo6eEEisqPoO2NweDnsrug2cY758V6vWEm0+5
        TrNQBdBJKMOW/De9/tyUlQxIf9VKmUyU+m8PJA==
        -----END EC PRIVATE KEY-----
        """;

    internal const string Ed448 = """
        -----BEGIN PRIVATE KEY-----
        MEcCAQAwBQYDK2VxBDsEOYyoE9rqvS1XzSsE32JT+N5b/QwpRyHsykb4MmhyqSWW
        HtwW98wzKJg3Cy+PadfNjrKILsKLPUNZgQ==
        -----END PRIVATE KEY-----
        """;

    internal const string X25519 = """
        -----BEGIN PRIVATE KEY-----
        MC4CAQAwBQYDK2VuBCIEIAC0Y/UOVKw3Uxc+oiCeIuYIPXT3uyFHecAqg2yH34pY
        -----END PRIVATE KEY-----
        """;

    internal const string Secp256k1 = """
        -----BEGIN EC PRIVATE KEY-----
        MHQCAQEEILghZledB8phKg4trkFmjXk5Xh3ADJapXK7XLT4L4GDioAcGBSuBBAAK
        oUQDQgAEuXrk6MVI2cCbadYYd/zACsirEXOkCVa3ONsEUV2UOnnGE0t0gNi2KnJo
        8qorbBdrPAmCsUUdUkGXdykhaJShWw==
        -----END EC PRIVATE KEY-----
        """;

    internal const string Brainpool = """
        -----BEGIN PRIVATE KEY-----
        MIGIAgEAMBQGByqGSM49AgEGCSskAwMCCAEBBwRtMGsCAQEEIJHYTURknmFvHEtV
        IihJ83hD184eV46O5EczbIvlI2lVoUQDQgAEEEiIo/8MUw3vHvKntp3hzKwRNSm3
        5WGxDDr9Oa2W0btH+qTZFWg6fzpMT88jvhheZP2cXsqGIOF1ksSDjkeDcA==
        -----END PRIVATE KEY-----
        """;
}
