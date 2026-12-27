using System.Buffers.Binary;
using System.IO.Pipes;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks.Sources;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// What a loaded key does, whatever file it came from. The files are the test keys of OpenSshKeyFileTests.
public sealed class SshPrivateKeyTests
{
    private const string Passphrase = OpenSshKeyFileTests.Passphrase;

    // Of the Ed25519 test key, out of ssh-keygen's PKCS#8 form of it.
    private const string Seed = "c287d68c9286aa4477f0555bf0444dc61876701f24c8110f19a1fcd42ce9bfdf";

    // One key of each kind, and with them every signature algorithm.
    private static readonly string[] Files =
    [
        OpenSshKeyFileTests.Ed25519,
        OpenSshKeyFileTests.P256,
        OpenSshKeyFileTests.P384,
        OpenSshKeyFileTests.P521,
        OpenSshKeyFileTests.Rsa1024,
    ];

    // Its signature over a file covers "SSHSIG", what the signature is for, and the hash of the file (OpenSSH's PROTOCOL.sshsig).
    // RSA with SHA-1 is left out, because this format does not allow it.
    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_verifies_the_signatures_of_every_algorithm()
    {
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        const string purpose = "test@darkraise.invalid";
        byte[] message = "a message of this test\n"u8.ToArray();
        byte[] signed = [.. "SSHSIG"u8, .. Text(purpose), .. Text(""), .. Text("sha512"), .. Field(SHA512.HashData(message))];
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-keys-");
        HashSet<SshSignatureAlgorithm> verified = [];
        try
        {
            foreach (string file in Files)
            {
                using SshPrivateKey key = Read(file);
                string signers = Path.Combine(folder.FullName, "signers");
                await File.WriteAllTextAsync(signers, $"tester {key.PublicKey}\n", TestContext.Current.CancellationToken);
                foreach (
                    SshSignatureAlgorithm algorithm in key.PublicKey.SignatureAlgorithms.Except([SshSignatureAlgorithm.RsaSha1])
                )
                {
                    byte[] blob =
                    [
                        .. "SSHSIG"u8,
                        .. Number(1),
                        .. Field(key.PublicKey.Blob.Span),
                        .. Text(purpose),
                        .. Text(""),
                        .. Text("sha512"),
                        .. Field(key.Sign(algorithm, signed)),
                    ];
                    string signature = Path.Combine(folder.FullName, "signature");
                    string armour = PemEncoding.WriteString("SSH SIGNATURE", blob) + "\n";
                    await File.WriteAllTextAsync(signature, armour, TestContext.Current.CancellationToken);
                    LimitedProgramResult result = await keygen.RunAsync(
                        message,
                        ["-Y", "verify", "-f", signers, "-I", "tester", "-n", purpose, "-s", signature]
                    );
                    bool isGood = result.ExitCode == 0 && result.Text.Contains("Good", StringComparison.Ordinal);
                    Assert.True(isGood, $"{algorithm}: {result.Text}");
                    verified.Add(algorithm);
                }
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        Assert.Equal(6, verified.Count);
    }

    [Fact]
    public void A_signature_names_its_algorithm_and_a_key_makes_only_those_of_its_type()
    {
        using SshPrivateKey rsa = Read(OpenSshKeyFileTests.Rsa1024);
        byte[] rsaStart = [.. Text("rsa-sha2-256"), .. Number(128)];
        Assert.Equal(rsaStart, rsa.Sign(SshSignatureAlgorithm.RsaSha256, "data"u8)[..^128]);
        byte[] sha1Start = [.. Text("ssh-rsa"), .. Number(128)];
        Assert.Equal(sha1Start, rsa.Sign(SshSignatureAlgorithm.RsaSha1, "data"u8)[..^128]);

        using SshPrivateKey ed25519 = Read(OpenSshKeyFileTests.Ed25519);
        byte[] ed25519Start = [.. Text("ssh-ed25519"), .. Number(64)];
        Assert.Equal(ed25519Start, ed25519.Sign(SshSignatureAlgorithm.Ed25519, "data"u8)[..^64]);

        (SshPrivateKey Key, SshSignatureAlgorithm Algorithm)[] refused =
        [
            (rsa, SshSignatureAlgorithm.Ed25519),
            (ed25519, SshSignatureAlgorithm.RsaSha512),
            (ed25519, SshSignatureAlgorithm.RsaSha1),
            (ed25519, SshSignatureAlgorithm.EcdsaNistP256),
        ];
        foreach ((SshPrivateKey key, SshSignatureAlgorithm algorithm) in refused)
        {
            Assert.Equal("algorithm", Assert.Throws<ArgumentException>(() => key.Sign(algorithm, "data"u8)).ParamName);
        }
    }

    // r and s are mpints: a zero byte in front where the first bit is set, and none where it is not needed (RFC 4251 section 5).
    // The platform gives those of P-521 in 66 bytes each, which have seven bits to spare, so one number in four loses a zero byte
    // and one in four keeps the one it has.
    [Fact]
    public void The_numbers_of_an_ECDSA_signature_are_written_as_the_wire_wants_them()
    {
        using SshPrivateKey key = Read(OpenSshKeyFileTests.P521);
        for (int i = 0; i < 32; i++)
        {
            ReadOnlySpan<byte> blob = key.Sign(SshSignatureAlgorithm.EcdsaNistP521, "data"u8);
            Assert.Equal(Text("ecdsa-sha2-nistp521"), blob[..23]);
            ReadOnlySpan<byte> numbers = blob[27..];
            Assert.Equal(numbers.Length, BinaryPrimitives.ReadInt32BigEndian(blob[23..]));
            for (int number = 0; number < 2; number++)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(numbers);
                ReadOnlySpan<byte> value = numbers.Slice(4, length);
                Assert.True(value[0] < 0x80 && (value[0] > 0 || value[1] >= 0x80), Convert.ToHexString(value));
                numbers = numbers[(4 + length)..];
            }

            Assert.True(numbers.IsEmpty);
        }
    }

    [Fact]
    public void A_disposed_key_signs_nothing_and_keeps_its_public_half()
    {
        foreach (string file in Files)
        {
            SshPrivateKey key = Read(file);
            SshSignatureAlgorithm algorithm = key.PublicKey.SignatureAlgorithms[0];
            string publicKey = key.PublicKey.ToString();
            key.Dispose();
            key.Dispose();
            Assert.Throws<ObjectDisposedException>(() => key.Sign(algorithm, "data"u8));
            Assert.Equal(publicKey, key.PublicKey.ToString());
            Assert.Equal(OpenSshKeyFileTests.Comment, key.Comment);
        }
    }

    // A signature from a cleared key would verify under no public half, and for Ed25519 it could give the private one away.
    [Fact(Timeout = 30_000)]
    public async Task A_key_that_is_disposed_while_it_signs_makes_no_false_signature()
    {
        foreach (string file in new[] { OpenSshKeyFileTests.Ed25519, OpenSshKeyFileTests.Rsa1024 })
        {
            SshPrivateKey key = Read(file);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // On threads of their own: they sign until the key is disposed, and what disposes it needs a thread of the pool. Four of
            // them held the whole pool of a machine with four processors, and every other test waited with this one.
            Task<int>[] signers =
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(_ =>
                        Task.Factory.StartNew(
                            () => SignUntilDisposed(key, started),
                            CancellationToken.None,
                            TaskCreationOptions.LongRunning,
                            TaskScheduler.Default
                        )
                    ),
            ];
            await started.Task.WaitAsync(TestContext.Current.CancellationToken);
            key.Dispose();
            int[] signatures = await Task.WhenAll(signers);
            Assert.InRange(signatures.Sum(), 1, int.MaxValue);
        }
    }

    // The doubles of these tests make a security key this way, whose signatures no key file could give.
    [Fact]
    public void A_key_is_made_of_what_signs_for_it()
    {
        SshPrivateKeyEd25519 material = SshPrivateKeyEd25519.Create(Convert.FromHexString(Seed));
        SshPrivateKey key = SshPrivateKey.FromMaterial(material, "in memory");
        Assert.Equal("in memory", key.Comment);
        Assert.Empty(key.Certificates);
        Assert.Null(key.CertificateFailure);
        OpenSshKeyFileTests.AssertSigns(key, OpenSshKeyFileTests.Ed25519Public);

        key.Dispose();
        Assert.Throws<ObjectDisposedException>(() => key.Sign(SshSignatureAlgorithm.Ed25519, "a message"u8));
    }

    [Fact]
    public void A_file_may_be_as_long_as_the_limit()
    {
        byte[] file = OpenSshKeyFileTests.Bytes(OpenSshKeyFileTests.Ed25519);
        using SshPrivateKey key = SshPrivateKey.Parse(file, limits: new RemoteLimits { MaxKeyFileLength = file.Length });
        var limits = new RemoteLimits { MaxKeyFileLength = file.Length - 1 };
        SshKeyException error = Assert.Throws<SshKeyException>(() => SshPrivateKey.Parse(file, limits: limits).Dispose());
        Assert.Equal(SshKeyError.TooLarge, error.Reason);
        Assert.Contains($"MaxKeyFileLength is {file.Length - 1};", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.Equal(key.PublicKey, SshPrivateKey.ReadPublicHalf(file, RemoteLimits.Default));
        Assert.Null(SshPrivateKey.ReadPublicHalf(file, limits));
    }

    [Fact]
    public void A_file_shows_its_public_half_as_far_as_it_is_in_the_clear()
    {
        (string File, string? PublicKey)[] rows =
        [
            (OpenSshKeyFileTests.P384, OpenSshKeyFileTests.P384Public),
            (OpenSshKeyFileTests.ChaCha20Poly1305, OpenSshKeyFileTests.Ed25519Public),
            (PemKeyFileTests.P256Sec1, OpenSshKeyFileTests.P256Public),
            (PemKeyFileTests.Ed25519Pkcs8, OpenSshKeyFileTests.Ed25519Public),
            (PemKeyFileTests.P256Sec1Locked, null),
            (PemKeyFileTests.Ed25519Pkcs8Locked, null),
            (PemKeyFileTests.X25519, null),
            ("no key", null),
        ];
        foreach ((string file, string? publicKey) in rows)
        {
            // The private half may stand beside it as clear as it does, so nothing of the file may stay behind.
            List<byte[]> buffers = [];
            SecretBuffer.CreatedForTests = buffers.Add;
            try
            {
                SshPublicKey? shown = SshPrivateKey.ReadPublicHalf(OpenSshKeyFileTests.Bytes(file), RemoteLimits.Default);
                Assert.Equal(publicKey, shown?.ToString());
            }
            finally
            {
                SecretBuffer.CreatedForTests = null;
            }

            Assert.Equal(file != "no key", buffers.Count > 0);
            Assert.DoesNotContain(buffers, buffer => buffer.AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    // Every buffer that held the decoded file, a derived key, a decrypted section or a number of the key, whichever way the
    // reading ends. The seed of an Ed25519 key is the one thing that a loaded key keeps; the platform keeps those of the other
    // types. A pinned array, of which no collection makes a copy, counts as the oldest generation from the start.
    [Fact]
    public void Nothing_of_a_key_is_left_in_memory()
    {
        // Ed25519 keys that are made before it shows that the file's public half is another's.
        string otherSeed = OpenSshKeyFileTests.Damaged(OpenSshKeyFileTests.Ed25519, 161);
        string otherPublicHalf = PemEncoding.WriteString(
            "PRIVATE KEY",
            Convert.FromHexString("3051020101300506032b657004220420" + Seed + "812100" + new string('0', 64))
        );

        // Whole groups of base64 stand in front of what is none.
        string noBase64 = PemKeyFileTests.P256Sec1Locked.Replace("Cexs=", "Cex!=", StringComparison.Ordinal);
        string damaged = OpenSshKeyFileTests.Ed25519.Replace(
            "b3BlbnNzaC1rZXktdjE",
            "b3BlbnNzaC1rZXktdjI",
            StringComparison.Ordinal
        );
        (string File, string? Passphrase, bool Loads)[] rows =
        [
            (OpenSshKeyFileTests.Ed25519, null, true),
            (OpenSshKeyFileTests.P256, null, true),
            (OpenSshKeyFileTests.Rsa1024, null, true),
            (OpenSshKeyFileTests.Aes256Ctr, Passphrase, true),
            (OpenSshKeyFileTests.Aes256Ctr, "wrong", false),
            (OpenSshKeyFileTests.ChaCha20Poly1305, Passphrase, true),
            (OpenSshKeyFileTests.ChaCha20Poly1305, "wrong", false),
            (PemKeyFileTests.RsaPkcs1Locked, Passphrase, true),
            (PemKeyFileTests.RsaPkcs1Locked, "wrong", false),
            (PemKeyFileTests.P256Sec1Locked, "wrong 89", false),
            (PemKeyFileTests.Ed25519Pkcs8Locked, Passphrase, true),
            (PemKeyFileTests.Ed25519Pkcs8Locked, "wrong", false),
            (PemKeyFileTests.Ed25519Pkcs8Locked, "wrong 97", false),
            (PemKeyFileTests.P256Sec1NoPublic, null, true),
            (PemKeyFileTests.X25519, null, false),
            (damaged, null, false),
            (otherSeed, null, false),
            (otherPublicHalf, null, false),
            (noBase64, null, false),
        ];
        for (int row = 0; row < rows.Length; row++)
        {
            (string file, string? passphrase, bool loads) = rows[row];
            List<byte[]> buffers = [];
            SshPrivateKey? key = null;
            SecretBuffer.CreatedForTests = buffers.Add;
            try
            {
                using RemoteSecret? secret = passphrase is null ? null : RemoteSecret.FromText(passphrase);
                key = SshPrivateKey.Parse(OpenSshKeyFileTests.Bytes(file), secret);
            }
            catch (SshKeyException)
            {
                // The row says whether it had to load.
            }
            finally
            {
                SecretBuffer.CreatedForTests = null;
            }

            Assert.True(loads == (key is not null), $"row {row}");
            Assert.NotEmpty(buffers);
            Assert.All(buffers, buffer => Assert.Equal(GC.MaxGeneration, GC.GetGeneration(buffer)));
            byte[][] kept = [.. buffers.Where(buffer => buffer.AsSpan().ContainsAnyExcept((byte)0))];
            if (key?.PublicKey.KeyType == "ssh-ed25519")
            {
                Assert.Equal(Seed, Convert.ToHexStringLower(Assert.Single(kept)));
            }
            else
            {
                Assert.True(kept.Length == 0, $"row {row} left {kept.Length} buffers");
            }

            key?.Dispose();
            Assert.True(buffers.TrueForAll(buffer => !buffer.AsSpan().ContainsAnyExcept((byte)0)), $"row {row}, disposed");
        }
    }

    [Fact]
    public void A_question_for_a_passphrase_checks_what_it_says()
    {
        var request = new SshPassphraseRequest("id_ed25519", 1);
        Assert.Equal(("id_ed25519", 2), (request.Path, (request with { Attempt = 2 }).Attempt));
        Assert.Equal("Path", Assert.Throws<ArgumentNullException>(() => new SshPassphraseRequest(null!, 1)).ParamName);
        Assert.Equal("Path", Assert.Throws<ArgumentException>(() => new SshPassphraseRequest("", 1)).ParamName);
        Assert.Equal("Path", Assert.Throws<ArgumentException>(() => request with { Path = "" }).ParamName);
        Assert.Equal("Attempt", Assert.Throws<ArgumentOutOfRangeException>(() => new SshPassphraseRequest("a", 0)).ParamName);
        Assert.Equal("Attempt", Assert.Throws<ArgumentOutOfRangeException>(() => request with { Attempt = 0 }).ParamName);
    }

    // An SSH string: its length in four bytes, the highest first, and its bytes.
    internal static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    internal static byte[] Text(string value) => Field(Encoding.ASCII.GetBytes(value));

    internal static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static SshPrivateKey Read(string file) => SshPrivateKey.Parse(OpenSshKeyFileTests.Bytes(file));

    // Signs until the key is disposed, and returns how often it did.
    private static int SignUntilDisposed(SshPrivateKey key, TaskCompletionSource started)
    {
        SshSignatureAlgorithm algorithm = key.PublicKey.SignatureAlgorithms[0];
        for (int count = 0; ; count++)
        {
            byte[] signature;
            try
            {
                signature = key.Sign(algorithm, "data"u8);
            }
            catch (ObjectDisposedException)
            {
                return count;
            }

            Assert.True(key.PublicKey.Verify(algorithm, "data"u8, signature));
            started.TrySetResult();
        }
    }
}

// Loading a key from the file system, with its questions for a passphrase.
public sealed class SshPrivateKeyLoadTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-keys-");

    // Every secret that a callback of a test gave away.
    private readonly List<RemoteSecret> _given = [];

    // Every question that a callback of a test was asked.
    private readonly List<SshPassphraseRequest> _asked = [];

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task A_file_that_is_not_encrypted_asks_nothing()
    {
        string path = Write(OpenSshKeyFileTests.P384);
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(path, Answer("not needed"));
        Assert.Equal(OpenSshKeyFileTests.P384Public, key.PublicKey.ToString());
        Assert.Equal(OpenSshKeyFileTests.Comment, key.Comment);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task A_wrong_passphrase_is_asked_for_again()
    {
        string path = Write(OpenSshKeyFileTests.Aes256Gcm);
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(path, Answer("wrong", "", OpenSshKeyFileTests.Passphrase));
        Assert.Equal(OpenSshKeyFileTests.Ed25519Public, key.PublicKey.ToString());
        SshPassphraseRequest[] expected = [new(path, 1), new(path, 2), new(path, 3)];
        Assert.Equal(expected, _asked);
        AssertSecretsAreDisposed(3);
    }

    [Fact]
    public async Task Three_wrong_passphrases_are_enough()
    {
        string path = Write(OpenSshKeyFileTests.Aes256Ctr);
        SshKeyException error = await RefusalAsync(path, Answer("wrong", "wrong", "wrong", OpenSshKeyFileTests.Passphrase));
        Assert.Equal(SshKeyError.WrongPassphrase, error.Reason);
        Assert.Equal(3, _asked.Count);
        AssertSecretsAreDisposed(3);
    }

    [Fact]
    public async Task An_encrypted_file_without_a_passphrase_says_so()
    {
        string path = Write(PemKeyFileTests.Ed25519Pkcs8Locked);
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, null)).Reason);
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, Answer([null]))).Reason);
        Assert.Single(_asked);

        // A callback with nothing but a stored passphrase gives up when that was wrong.
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, Answer("wrong", null))).Reason);
        Assert.Equal(3, _asked.Count);
        AssertSecretsAreDisposed(1);
    }

    [Fact]
    public async Task Nobody_is_asked_for_a_file_that_cannot_be_opened()
    {
        (string File, SshKeyError Reason)[] rows =
        [
            (OpenSshKeyFileTests.TripleDes, SshKeyError.Unsupported),
            (PemKeyFileTests.PbeMd5Des, SshKeyError.Unsupported),
            (PemKeyFileTests.P256Sec1TripleDes, SshKeyError.Unsupported),
            (WithRounds(uint.MaxValue), SshKeyError.TooLarge),
            (WithRounds(0), SshKeyError.Malformed),
            ("no key", SshKeyError.Malformed),
            ("PuTTY-User-Key-File-1: ssh-rsa\r\n", SshKeyError.Unsupported),
            (SecurityKeyFile(OpenSshKeyFileTests.SkEd25519, isEncrypted: false), SshKeyError.Unsupported),
            (SecurityKeyFile(OpenSshKeyFileTests.SkEd25519, isEncrypted: true), SshKeyError.Unsupported),
            (SecurityKeyFile(OpenSshKeyFileTests.SkP256, isEncrypted: false), SshKeyError.Unsupported),
            (SecurityKeyFile(OpenSshKeyFileTests.SkP256, isEncrypted: true), SshKeyError.Unsupported),
        ];
        foreach ((string file, SshKeyError reason) in rows)
        {
            Assert.Equal(reason, (await RefusalAsync(Write(file), Answer("not needed"))).Reason);
        }

        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_PuTTY_file_asks_again_after_a_wrong_passphrase(int version)
    {
        PuttyKeyFileTests.Parts parts = LockedPutty(version);
        string path = Write(parts.Write());
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(path, Answer("wrong", "", OpenSshKeyFileTests.Passphrase));
        Assert.Equal(parts.PublicLine, key.PublicKey.ToString());
        Assert.Equal(Encoding.ASCII.GetString(parts.Comment), key.Comment);
        SshPassphraseRequest[] expected = [new(path, 1), new(path, 2), new(path, 3)];
        Assert.Equal(expected, _asked);
        AssertSecretsAreDisposed(3);

        SshKeyException error = await RefusalAsync(path, Answer("wrong", "wrong", "wrong", OpenSshKeyFileTests.Passphrase));
        Assert.Equal(SshKeyError.WrongPassphrase, error.Reason);
        Assert.Equal(6, _asked.Count);
        AssertSecretsAreDisposed(6);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_encrypted_PuTTY_file_without_a_passphrase_says_so(int version)
    {
        string path = Write(LockedPutty(version).Write());
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, null)).Reason);
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, Answer([null]))).Reason);
        Assert.Single(_asked);
        Assert.Equal(SshKeyError.PassphraseRequired, (await RefusalAsync(path, Answer("wrong", null))).Reason);
        Assert.Equal(3, _asked.Count);
        AssertSecretsAreDisposed(1);
    }

    [Fact]
    public async Task Nobody_is_asked_for_a_PuTTY_file_that_cannot_be_opened()
    {
        PuttyKeyFileTests.Parts parts = LockedPutty(3);
        string good = Text(parts);
        SshPublicKey certified = SshPublicKey.FromBlob(parts.PublicBlob);
        string[] certificate = new CertificateBuilder(certified, PeerKeys.Ed25519Host) { Principals = ["a", "b", "c"] }
            .Line()
            .Split(' ');
        PuttyKeyFileTests.Parts stored = parts with
        {
            Algorithm = certificate[0],
            PublicBlob = Convert.FromBase64String(certificate[1]),
        };
        string withCertificate = Text(stored);
        string unsigned = Text(stored with { PublicBlob = [.. stored.PublicBlob[..^1], (byte)(stored.PublicBlob[^1] ^ 1)] });
        RemoteLimits usual = RemoteLimits.Default;
        (string Name, string File, RemoteLimits Limits, SshKeyError Reason)[] rows =
        [
            ("a long file", good, new() { MaxKeyFileLength = good.Length - 1 }, SshKeyError.TooLarge),
            ("much memory", Put(good, "Argon2-Memory: 8", "Argon2-Memory: 262145"), usual, SshKeyError.TooLarge),
            ("much work", Put(good, "Argon2-Passes: 1", "Argon2-Passes: 4294967295"), usual, SshKeyError.TooLarge),
            ("many names", withCertificate, new() { MaxCertificateEntries = 2 }, SshKeyError.TooLarge),
            ("another encryption", Put(good, "aes256-cbc", "aes256-gcm"), usual, SshKeyError.Unsupported),
            ("another version", Put(good, "File-3", "File-4"), usual, SshKeyError.Unsupported),
            ("another type of key", Put(good, "ssh-ed25519", "ssh-ed448"), usual, SshKeyError.Unsupported),
            ("another derivation", Put(good, "Argon2id", "scrypt"), usual, SshKeyError.Malformed),
            ("no MAC", Put(good, "Private-MAC", "Private-Hash"), usual, SshKeyError.Malformed),
            ("a line too few", Put(good, "Public-Lines: 2", "Public-Lines: 3"), usual, SshKeyError.Malformed),
            ("half a block", Text(parts with { Stored = new byte[40] }), usual, SshKeyError.Malformed),
            ("a certificate that does not hold", unsigned, usual, SshKeyError.Malformed),
        ];
        foreach ((string name, string file, RemoteLimits limits, SshKeyError reason) in rows)
        {
            SshKeyException error = await Assert.ThrowsAsync<SshKeyException>(() =>
                SshPrivateKey.LoadAsync(Write(file), Answer("not needed"), limits)
            );
            Assert.Equal((name, reason), (name, error.Reason));
        }

        Assert.Empty(_asked);

        // The files they were made of ask.
        foreach (string file in new[] { good, withCertificate })
        {
            using SshPrivateKey key = await SshPrivateKey.LoadAsync(Write(file), Answer(OpenSshKeyFileTests.Passphrase));
            Assert.Equal(certified, key.PublicKey);
        }

        Assert.Equal(2, _asked.Count);
    }

    // The passphrase was the right one, so another would not help. The bit is one of the padding behind the key.
    [Fact]
    public async Task A_file_that_opens_and_is_damaged_inside_asks_for_no_other_passphrase()
    {
        string path = Write(OpenSshKeyFileTests.Damaged(OpenSshKeyFileTests.Aes256Ctr, ^1));
        SshKeyException error = await RefusalAsync(path, Answer(OpenSshKeyFileTests.Passphrase, "not needed"));
        Assert.Equal(SshKeyError.Malformed, error.Reason);
        Assert.Single(_asked);
        AssertSecretsAreDisposed(1);
    }

    [Fact]
    public async Task What_the_callback_throws_comes_out_unchanged()
    {
        var thrown = new InvalidOperationException("the window was closed");
        string path = Write(OpenSshKeyFileTests.Aes256Ctr);
        Exception? caught = await Record.ExceptionAsync(() => SshPrivateKey.LoadAsync(path, (_, _) => throw thrown));
        Assert.Same(thrown, caught);
    }

    [Fact]
    public async Task What_the_file_system_throws_comes_out_unchanged()
    {
        string missing = Path.Combine(_folder.FullName, "missing");
        await Assert.ThrowsAsync<FileNotFoundException>(() => SshPrivateKey.LoadAsync(missing));
        string below = Path.Combine(missing, "below");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => SshPrivateKey.LoadAsync(below));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SshPrivateKey.LoadAsync(_folder.FullName));
    }

    [Fact]
    public async Task A_path_is_needed()
    {
        ArgumentNullException none = await Assert.ThrowsAsync<ArgumentNullException>(() => SshPrivateKey.LoadAsync(null!));
        Assert.Equal("path", none.ParamName);
        ArgumentException empty = await Assert.ThrowsAsync<ArgumentException>(() => SshPrivateKey.LoadAsync(""));
        Assert.Equal("path", empty.ParamName);
    }

    [Fact]
    public async Task A_file_may_be_as_long_as_the_limit()
    {
        string path = Write(OpenSshKeyFileTests.Ed25519);
        int length = OpenSshKeyFileTests.Ed25519.Length;
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(path, limits: new RemoteLimits { MaxKeyFileLength = length });
        Assert.Equal(OpenSshKeyFileTests.Ed25519Public, key.PublicKey.ToString());

        // No buffer is made for a longer one.
        (Task<SshPrivateKey> load, List<byte[]> buffers) = Load(path, new RemoteLimits { MaxKeyFileLength = length - 1 });
        SshKeyException error = await Assert.ThrowsAsync<SshKeyException>(() => load);
        Assert.Equal(SshKeyError.TooLarge, error.Reason);
        Assert.Empty(buffers);
    }

    // A device says that it has no length and never ends. Windows has none that opens like a file, but a pipe whose writer neither
    // goes on nor closes it is the same. The buffer starts with one byte and is outgrown again and again.
    [Fact(Timeout = 30_000)]
    public async Task A_file_without_an_end_is_too_large_and_leaves_nothing_in_memory()
    {
        const int Limit = 5_000;
        string path = "/dev/urandom";
        NamedPipeServerStream? pipe = null;
        Task writing = Task.CompletedTask;
        if (OperatingSystem.IsWindows())
        {
            string name = $"darkraise-keys-{Guid.NewGuid():N}";
            path = @"\\?\pipe\" + name;
            pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            writing = WriteAsync(pipe, [.. Enumerable.Repeat((byte)0xA5, Limit + 1)]);
        }

        await using (pipe)
        {
            (Task<SshPrivateKey> load, List<byte[]> buffers) = Load(path, new RemoteLimits { MaxKeyFileLength = Limit });
            SshKeyException error = await Assert.ThrowsAsync<SshKeyException>(() => load);
            await writing;

            Assert.Equal(SshKeyError.TooLarge, error.Reason);
            Assert.NotEmpty(buffers);
            Assert.DoesNotContain(buffers, buffer => buffer.AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    [Fact]
    public async Task A_cancelled_token_ends_the_load()
    {
        using var source = new CancellationTokenSource();
        CancellationToken given = default;
        string path = Write(OpenSshKeyFileTests.Aes256Ctr);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshPrivateKey.LoadAsync(
                path,
                (_, token) =>
                {
                    given = token;
                    source.Cancel();
                    return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
                },
                cancellationToken: source.Token
            )
        );
        Assert.Equal(source.Token, given);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshPrivateKey.LoadAsync(path, Answer("not needed"), cancellationToken: source.Token)
        );
        Assert.Empty(_asked);
    }

    [Fact(Timeout = 60_000)]
    public async Task Cancelling_ends_a_load_that_derives()
    {
        var ended = new TaskCompletionSource<Task>();
        SshPrivateKey.AbandonedForTests.Value = ended.SetResult;
        using var source = new CancellationTokenSource();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshPrivateKey.LoadAsync(
                Write(WithRounds(2_048)),
                (_, _) =>
                {
                    source.CancelAfter(TimeSpan.FromMilliseconds(20));
                    return Give("whatever");
                },
                cancellationToken: source.Token
            )
        );
        Assert.Equal(source.Token, error.CancellationToken);
        AssertSecretsAreDisposed(1);

        // The derivation stops too. At its end it would have found that the passphrase is wrong.
        Task abandoned = await ended.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(abandoned.IsCanceled, $"{abandoned.Status}");
    }

    // A passphrase may come on a thread that has windows to draw, and the load goes on from there.
    [Fact(Timeout = 30_000)]
    public async Task The_thread_that_gives_the_passphrase_does_not_derive_the_key()
    {
        var answer = new AnswerOnThread(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
        Task<SshPrivateKey> load = SshPrivateKey.LoadAsync(
            Write(OpenSshKeyFileTests.Aes256Ctr),
            (_, _) => new ValueTask<RemoteSecret?>(answer, token: 0)
        );
        Action goOn = await answer.Awaited;
        List<byte[]> buffers = [];
        SecretBuffer.CreatedForTests = buffers.Add;
        try
        {
            goOn();
        }
        finally
        {
            SecretBuffer.CreatedForTests = null;
        }

        using SshPrivateKey key = await load;
        Assert.Equal(OpenSshKeyFileTests.Ed25519Public, key.PublicKey.ToString());
        Assert.Empty(buffers);
    }

    [Fact]
    public async Task The_bytes_of_the_file_are_cleared()
    {
        (Task<SshPrivateKey> load, List<byte[]> buffers) = Load(Write(OpenSshKeyFileTests.Ed25519));
        using SshPrivateKey key = await load;
        Assert.NotEmpty(buffers);
        byte[] file = buffers[0];
        Assert.InRange(file.Length, OpenSshKeyFileTests.Ed25519.Length, OpenSshKeyFileTests.Ed25519.Length + 1);
        Assert.False(file.AsSpan().ContainsAnyExcept((byte)0));
    }

    // Starts a load, and returns with it the buffers that it makes, on whatever thread. The first is that of the file.
    private static (Task<SshPrivateKey> Load, List<byte[]> Buffers) Load(string path, RemoteLimits? limits = null)
    {
        List<byte[]> buffers = [];
        SecretBuffer.CreatedInFlowForTests.Value = buffers.Add;
        try
        {
            return (SshPrivateKey.LoadAsync(path, null, limits, TestContext.Current.CancellationToken), buffers);
        }
        finally
        {
            SecretBuffer.CreatedInFlowForTests.Value = null;
        }
    }

    // Ends when the other side has read all of it.
    private static async Task WriteAsync(NamedPipeServerStream pipe, byte[] bytes)
    {
        await pipe.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        await pipe.WriteAsync(bytes, TestContext.Current.CancellationToken);
    }

    private string Write(string file) => Write(OpenSshKeyFileTests.Bytes(file));

    private string Write(byte[] file)
    {
        string path = Path.Combine(_folder.FullName, Path.GetRandomFileName());
        File.WriteAllBytes(path, file);
        return path;
    }

    private static PuttyKeyFileTests.Parts LockedPutty(int version) =>
        new() { Version = version, Passphrase = Encoding.ASCII.GetBytes(OpenSshKeyFileTests.Passphrase) };

    private static string Text(PuttyKeyFileTests.Parts parts) => Encoding.ASCII.GetString(parts.Write());

    private static string Put(string file, string part, string with)
    {
        Assert.Contains(part, file, StringComparison.Ordinal);
        return file.Replace(part, with, StringComparison.Ordinal);
    }

    // Gives one answer after another; null is an answer too.
    private Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>> Answer(params string?[] answers)
    {
        var rest = new Queue<string?>(answers);
        return (request, _) =>
        {
            _asked.Add(request);
            return Give(rest.Dequeue());
        };
    }

    private ValueTask<RemoteSecret?> Give(string? passphrase)
    {
        if (passphrase is null)
        {
            return ValueTask.FromResult<RemoteSecret?>(null);
        }

        RemoteSecret secret = RemoteSecret.FromText(passphrase);
        _given.Add(secret);
        return ValueTask.FromResult<RemoteSecret?>(secret);
    }

    private static Task<SshKeyException> RefusalAsync(
        string path,
        Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>>? passphrase
    ) => Assert.ThrowsAsync<SshKeyException>(() => SshPrivateKey.LoadAsync(path, passphrase));

    private static string SecurityKeyFile(string type, bool isEncrypted) =>
        Encoding.ASCII.GetString(OpenSshKeyFileTests.SecurityKeyFile(type, isEncrypted));

    private void AssertSecretsAreDisposed(int count)
    {
        Assert.Equal(count, _given.Count);
        foreach (RemoteSecret secret in _given)
        {
            Assert.Throws<ObjectDisposedException>(() => _ = secret.Span.Length);
        }
    }

    // The encrypted test file with another number of rounds, which stands behind the salt of 16 bytes.
    private static string WithRounds(uint rounds)
    {
        string file = OpenSshKeyFileTests.Aes256Ctr;
        byte[] content = Convert.FromBase64String(file[PemEncoding.Find(file).Base64Data]);
        int options =
            "openssh-key-v1\0"u8.Length + SshPrivateKeyTests.Text("aes256-ctr").Length + SshPrivateKeyTests.Text("bcrypt").Length;
        BinaryPrimitives.WriteUInt32BigEndian(content.AsSpan(options + 4 + 4 + 16), rounds);
        return PemEncoding.WriteString("OPENSSH PRIVATE KEY", content);
    }

    // The answer of a callback, which is there once somebody waits for it. What waits goes on inside the action, on the thread
    // that runs it.
    private sealed class AnswerOnThread(RemoteSecret answer) : IValueTaskSource<RemoteSecret?>
    {
        private readonly TaskCompletionSource<Action> _awaited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _isGiven;

        public Task<Action> Awaited => _awaited.Task;

        public RemoteSecret? GetResult(short token) => answer;

        public ValueTaskSourceStatus GetStatus(short token) =>
            _isGiven ? ValueTaskSourceStatus.Succeeded : ValueTaskSourceStatus.Pending;

        public void OnCompleted(
            Action<object?> continuation,
            object? state,
            short token,
            ValueTaskSourceOnCompletedFlags flags
        ) =>
            _awaited.SetResult(() =>
            {
                _isGiven = true;
                continuation(state);
            });
    }
}

public sealed class RsaExponentsTests
{
    [Fact]
    public void Derive_gives_what_BigInteger_gives()
    {
        var random = new Random(20261223);
        List<string> wrong = [];
        foreach (int size in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 63, 64, 65, 128 })
        {
            for (int round = 0; round < 12; round++)
            {
                byte[] p = Odd(random, size, highest: round % 3 == 0);
                byte[] q = Odd(random, size, highest: round % 3 == 1);
                byte[] d = new byte[2 * size];
                random.NextBytes(d);
                Compare(d, p, q, size + (round % 4), wrong);
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // A number whose bits are all set leaves a bit above the last word at nearly every step, and d is chosen around the multiples
    // of p - 1.
    [Fact]
    public void Derive_holds_at_the_edges()
    {
        List<string> wrong = [];
        BigInteger[] numbers = [3, 5, 0xFFFF_FFFF, BigInteger.Pow(2, 64) - 1, BigInteger.Pow(2, 1_024) - 1];
        foreach (BigInteger p in numbers)
        {
            foreach (BigInteger times in new BigInteger[] { 0, 1, 2, p })
            {
                foreach (int offset in new[] { 0, 1, -1 })
                {
                    BigInteger d = (times * (p - 1)) + offset;
                    if (d >= 0)
                    {
                        Compare(Write(d), Write(p), [.. new byte[3], 7], 130, wrong);
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Compare([], [3], [5], 1, wrong);
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("p", new byte[] { 0, 0 }, new byte[] { 5 }, 2)]
    [InlineData("p", new byte[] { 0, 1 }, new byte[] { 5 }, 2)]
    [InlineData("p", new byte[] { 2 }, new byte[] { 5 }, 1)]
    [InlineData("q", new byte[] { 5 }, new byte[] { 1, 0 }, 2)]
    [InlineData("q", new byte[] { 5 }, new byte[] { 1, 1 }, 1)]
    public void What_is_no_prime_or_does_not_fit_is_refused(string name, byte[] p, byte[] q, int size)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            RsaExponents.Derive([9], p, q, new byte[size], new byte[size])
        );
        Assert.Equal(name, error.ParamName);
    }

    [Fact]
    public void A_prime_longer_than_half_of_any_key_is_refused()
    {
        byte[] longest = [.. Enumerable.Repeat((byte)0xFF, 1_024)];
        byte[] result = new byte[1_100];
        RsaExponents.Derive([9], longest, longest, result, result);
        Assert.Equal(new BigInteger(9), Read(result));
        byte[] longer = [.. longest, 1];
        Assert.Throws<ArgumentException>(() => RsaExponents.Derive([9], longer, longest, result, result));
        Assert.Throws<ArgumentException>(() => RsaExponents.Derive([9], [], longest, result, result));
    }

    // The key with p = 61 and q = 53, which many books work out: 17 undoes 53 modulo 60 and 49 modulo 52, and 38 times 53 is 1
    // modulo 61.
    [Fact]
    public void Match_tells_whether_the_numbers_belong_together()
    {
        byte[] numbers = [17, 61, 53, 53, 49, 38];
        Assert.True(Match(numbers));
        for (int i = 0; i < numbers.Length; i++)
        {
            byte[] other = [.. numbers];
            other[i] ^= 2;
            Assert.False(Match(other), $"number {i}");
        }

        // The same numbers with zeros in front, and what is 1 only behind a second division.
        Assert.True(RsaExponents.Match([0, 17], [0, 0, 61], [0, 0, 0, 0, 53], [0, 53], [0, 0, 49], [0, 38]));
        Assert.True(Match([17, 61, 53, 53 + 60, 49 + 52, 38 + 61]));

        // What is left of 257 modulo 65,536 is 257 itself, which ends in a byte of 1. The other two numbers fit.
        Assert.False(RsaExponents.Match([1, 1], [1, 0, 1], [53], [1], [17], [0xCA, 0xDF]));

        static bool Match(byte[] n) => RsaExponents.Match([n[0]], [n[1]], [n[2]], [n[3]], [n[4]], [n[5]]);
    }

    // The results have `size` bytes, however short they are.
    private static void Compare(byte[] d, byte[] p, byte[] q, int size, List<string> wrong)
    {
        byte[] dp = [.. Enumerable.Repeat((byte)0xA5, size)];
        byte[] dq = [.. dp];
        RsaExponents.Derive(d, p, q, dp, dq);
        if (Read(dp) != Read(d) % (Read(p) - 1) || Read(dq) != Read(d) % (Read(q) - 1))
        {
            wrong.Add($"d {Convert.ToHexString(d)}, p {Convert.ToHexString(p)}, q {Convert.ToHexString(q)}");
        }
    }

    private static byte[] Odd(Random random, int size, bool highest)
    {
        byte[] number = new byte[size];
        random.NextBytes(number);
        number[^1] |= 3;
        if (highest)
        {
            number[0] |= 0x80;
        }

        return number;
    }

    private static BigInteger Read(byte[] number) => new(number, isUnsigned: true, isBigEndian: true);

    private static byte[] Write(BigInteger number) => number.ToByteArray(isUnsigned: true, isBigEndian: true);
}
