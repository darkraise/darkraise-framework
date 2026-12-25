using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// The format of OpenSSH's PROTOCOL.key. The constants at the end are test keys: ssh-keygen 10.6p2 made each of them for this
// class, they are used nowhere else, and their passphrase stands here. The files a test takes apart or builds follow the
// protocol text and share no code with the reader.
public sealed class OpenSshKeyFileTests
{
    internal const string Passphrase = "correct horse";
    internal const string Comment = "darkraise test key";

    internal const string SkEd25519 = "sk-ssh-ed25519@openssh.com";
    internal const string SkP256 = "sk-ecdsa-sha2-nistp256@openssh.com";

    // The file, and the key as ssh-keygen wrote it into the .pub file beside it.
    private static readonly Dictionary<string, (string File, string PublicKey)> Plain = new()
    {
        ["ed25519"] = (Ed25519, Ed25519Public),
        ["nistp256"] = (P256, P256Public),
        ["nistp384"] = (P384, P384Public),
        ["nistp521"] = (P521, P521Public),
        ["rsa of 1024 bits"] = (Rsa1024, Rsa1024Public),
        ["rsa of 2047 bits"] = (Rsa2047, Rsa2047Public),
    };

    // The Ed25519 key above under each cipher of ssh-keygen -Z, with one round of bcrypt.
    private static readonly Dictionary<string, string> Encrypted = new()
    {
        ["aes128-ctr"] = Aes128Ctr,
        ["aes192-ctr"] = Aes192Ctr,
        ["aes256-ctr"] = Aes256Ctr,
        ["aes128-cbc"] = Aes128Cbc,
        ["aes192-cbc"] = Aes192Cbc,
        ["aes256-cbc"] = Aes256Cbc,
        ["aes128-gcm@openssh.com"] = Aes128Gcm,
        ["aes256-gcm@openssh.com"] = Aes256Gcm,
        ["chacha20-poly1305@openssh.com"] = ChaCha20Poly1305,
    };

    // RFC 8032 section 7.1, test 1.
    private static readonly byte[] RfcSeed = Convert.FromHexString(
        "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60"
    );
    private static readonly byte[] RfcPublicKey = Convert.FromHexString(
        "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a"
    );

    public static TheoryData<string> PlainNames => [.. Plain.Keys];

    public static TheoryData<string> CipherNames => [.. Encrypted.Keys];

    [Theory]
    [MemberData(nameof(PlainNames))]
    public void A_key_of_each_type_is_read(string name)
    {
        (string text, string publicKey) = Plain[name];
        byte[] file = Bytes(text);
        Assert.True(OpenSshKeyFile.Matches(file));
        Assert.False(OpenSshKeyFile.IsEncrypted(file));
        Assert.Equal(publicKey, OpenSshKeyFile.ReadPublicHalf(file, RemoteLimits.Default)?.ToString());

        using SshPrivateKey key = SshPrivateKey.Parse(file);
        Assert.Equal(publicKey, key.PublicKey.ToString());
        Assert.Equal(Comment, key.Comment);
        AssertSigns(key, publicKey);
    }

    [Theory]
    [MemberData(nameof(CipherNames))]
    public void A_file_of_each_cipher_opens_with_its_passphrase_alone(string name)
    {
        byte[] file = Bytes(Encrypted[name]);
        Assert.True(OpenSshKeyFile.IsEncrypted(file));
        Assert.Equal(Ed25519Public, OpenSshKeyFile.ReadPublicHalf(file, RemoteLimits.Default)?.ToString());

        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase);
        Assert.Equal(Ed25519Public, key.PublicKey.ToString());
        Assert.Equal(Comment, key.Comment);
        AssertSigns(key, Ed25519Public);

        using RemoteSecret wrong = RemoteSecret.FromText("correct horsE");
        Assert.Equal(SshKeyError.WrongPassphrase, Refusal(file, wrong).Reason);
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(file).Reason);
    }

    // No file is encrypted with an empty passphrase, and bcrypt takes none.
    [Fact]
    public void An_empty_passphrase_is_a_wrong_one()
    {
        using RemoteSecret empty = new([]);
        Assert.Equal(SshKeyError.WrongPassphrase, Refusal(Bytes(Aes256Ctr), empty).Reason);
        using SshPrivateKey key = SshPrivateKey.Parse(Bytes(Ed25519), empty);
        Assert.Equal(Ed25519Public, key.PublicKey.ToString());
    }

    [Fact]
    public void A_file_under_3DES_is_unsupported_with_or_without_its_passphrase()
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (SshKeyException error in new[] { Refusal(Bytes(TripleDes)), Refusal(Bytes(TripleDes), passphrase) })
        {
            Assert.Equal(SshKeyError.Unsupported, error.Reason);
            Assert.Contains("3des-cbc", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(Ed25519Public, OpenSshKeyFile.ReadPublicHalf(Bytes(TripleDes), RemoteLimits.Default)?.ToString());
    }

    [Fact]
    public void A_file_whose_parts_do_not_fit_is_refused()
    {
        byte[] options = Options(salt: 16, rounds: 1);
        byte[] otherPublicKey = new byte[32];
        byte[] otherSeed = [.. RfcSeed];
        otherSeed[31] ^= 1;
        byte[] sectionStart = [.. Number(7), .. Number(7), .. Text("ssh-ed25519"), 0];
        (string Fault, Parts File, SshKeyError Reason, string Says)[] rows =
        [
            ("another magic", new() { Magic = "openssh-key-v2\0" }, SshKeyError.Malformed, ""),
            (
                "an unknown cipher",
                new()
                {
                    Cipher = "rot13",
                    Kdf = "bcrypt",
                    KdfOptions = options,
                },
                SshKeyError.Unsupported,
                "rot13"
            ),
            ("an unknown derivation", new() { Cipher = "aes256-ctr", Kdf = "scrypt" }, SshKeyError.Unsupported, "scrypt"),
            ("a cipher without a derivation", new() { Cipher = "aes256-ctr" }, SshKeyError.Malformed, ""),
            ("a derivation without a cipher", new() { Kdf = "bcrypt", KdfOptions = options }, SshKeyError.Malformed, ""),
            ("no key", new() { Count = 0 }, SshKeyError.Unsupported, "0"),
            ("two keys", new() { Count = 2 }, SshKeyError.Unsupported, "2"),
            ("a DSA key", new() { PublicBlob = Text("ssh-dss") }, SshKeyError.Unsupported, "ssh-dss"),
            (
                "a key of a newer type",
                new() { PublicBlob = Text("ssh-mldsa44-ed25519") },
                SshKeyError.Unsupported,
                "ssh-mldsa44-ed25519"
            ),
            ("a security key without its fields", new() { PublicBlob = Text(SkEd25519) }, SshKeyError.Malformed, ""),
            ("another key in the clear", new() { PublicBlob = Blob(otherPublicKey) }, SshKeyError.Malformed, ""),
            ("a public blob that goes on", new() { PublicBlob = [.. Blob(RfcPublicKey), 0] }, SshKeyError.Malformed, ""),
            ("two check numbers", new() { SecondCheck = 8 }, SshKeyError.Malformed, ""),
            ("another type inside", new() { Type = "ssh-rsa" }, SshKeyError.Malformed, ""),
            ("another first copy", new() { FirstCopy = otherPublicKey }, SshKeyError.Malformed, ""),
            ("a first copy of no length", new() { FirstCopy = [] }, SshKeyError.Malformed, ""),
            ("another second copy", new() { SecondCopy = otherPublicKey }, SshKeyError.Malformed, ""),
            ("no second copy", new() { SecondCopy = [] }, SshKeyError.Malformed, ""),
            ("another seed", new() { Seed = otherSeed }, SshKeyError.Malformed, ""),
            ("a seed that is too short", new() { Seed = RfcSeed[..31] }, SshKeyError.Malformed, ""),
            ("a padding that skips a number", new() { Padding = [1, 2, 3, 4, 5, 6, 8] }, SshKeyError.Malformed, ""),
            ("a padding that starts at zero", new() { Padding = [0, 1, 2, 3, 4, 5, 6] }, SshKeyError.Malformed, ""),
            ("a section that is no whole block", new() { Padding = [] }, SshKeyError.Malformed, ""),
            ("an empty section", new() { Section = [] }, SshKeyError.Malformed, ""),
            ("an empty section under a cipher", EncryptedParts(options) with { Section = [] }, SshKeyError.Malformed, ""),
            ("a section that ends in a field", new() { Section = sectionStart }, SshKeyError.Malformed, ""),
            ("something behind the section", new() { Tag = [0] }, SshKeyError.Malformed, ""),
            ("a P-256 key without its point", EcdsaParts(point: []), SshKeyError.Malformed, ""),
        ];

        List<string> wrong = [];
        foreach ((string fault, Parts file, SshKeyError reason, string says) in rows)
        {
            Exception? thrown = Record.Exception(() => SshPrivateKey.Parse(file.Write()).Dispose());
            if (
                thrown is not SshKeyException error
                || error.Reason != reason
                || !error.Message.Contains(says, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{fault}: {thrown?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        using SshPrivateKey good = SshPrivateKey.Parse(new Parts().Write());
        Assert.Equal(Blob(RfcPublicKey), good.PublicKey.Blob.ToArray());
        Assert.Equal("made by a test", good.Comment);
        using SshPrivateKey ecdsa = SshPrivateKey.Parse(EcdsaParts(SshPublicKey.Parse(P256Public).Blob[^65..].ToArray()).Write());
        Assert.Equal(P256Public, ecdsa.PublicKey.ToString());
    }

    // The file of a security key holds a handle, with which only the device signs. It is refused before anything is derived, and
    // without a passphrase as with one, for none would help.
    [Theory]
    [InlineData(SkEd25519, false)]
    [InlineData(SkEd25519, true)]
    [InlineData(SkP256, false)]
    [InlineData(SkP256, true)]
    public void The_file_of_a_security_key_sends_its_user_to_the_agent(string type, bool isEncrypted)
    {
        byte[] file = SecurityKeyFile(type, isEncrypted);
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        foreach (SshKeyException error in new[] { Refusal(file), Refusal(file, passphrase) })
        {
            Assert.Equal(SshKeyError.Unsupported, error.Reason);
            Assert.Contains(type, error.Message, StringComparison.Ordinal);
            Assert.Contains("ssh-add", error.Message, StringComparison.Ordinal);
            Assert.Contains("agent", error.Message, StringComparison.Ordinal);
        }

        // The login picks the key in the agent by it.
        string line = type == SkEd25519 ? OpenSshKey.SecurityKeyEd25519.Line : OpenSshKey.SecurityKeyP256.Line;
        SshPublicKey? shown = SshPrivateKey.ReadPublicHalf(file, RemoteLimits.Default);
        Assert.Equal(SshPublicKey.Parse(line), shown);
        Assert.True(shown?.IsSupported);
        Assert.Equal(isEncrypted, OpenSshKeyFile.IsEncrypted(file));
    }

    // Other programs than ssh-keygen fill up a section that ends on a block with a whole one. OpenSSH takes any number of bytes,
    // as long as they count, and they count modulo 256.
    [Theory]
    [InlineData("thirteen char", 8)]
    [InlineData("thirteen char", 0)]
    [InlineData("thirteen char", 264)]
    [InlineData("", 5)]
    public void Any_number_of_padding_bytes_that_count_is_accepted(string comment, int count)
    {
        byte[] padding = [.. Enumerable.Range(1, count).Select(i => (byte)i)];
        var parts = new Parts { Comment = Encoding.UTF8.GetBytes(comment), Padding = padding };
        using SshPrivateKey key = SshPrivateKey.Parse(parts.Write());
        Assert.Equal(comment, key.Comment);
        Assert.Equal(Blob(RfcPublicKey), key.PublicKey.Blob.ToArray());
    }

    [Fact]
    public void A_comment_comes_as_it_stands_with_bad_UTF8_replaced()
    {
        var parts = new Parts { Comment = [.. "caf\u00E9 \u001B[31m\r\n"u8, 0xFF, 0] };
        using SshPrivateKey key = SshPrivateKey.Parse(parts.Write());
        Assert.Equal("caf\u00E9 \u001B[31m\r\n\uFFFD\0", key.Comment);
    }

    // The name of a cipher goes into the message, and it is a stranger's.
    [Fact]
    public void Text_of_the_file_reaches_a_message_escaped_and_cut()
    {
        string name = "\u001B]0;x\u0007" + new string('a', 10_000);
        SshKeyException error = Refusal(new Parts { Cipher = name, Kdf = "bcrypt" }.Write());
        Assert.Equal(SshKeyError.Unsupported, error.Reason);
        Assert.DoesNotContain("\u001B", error.Message, StringComparison.Ordinal);
        Assert.Contains(@"\u001B]0;x\u0007aaa", error.Message, StringComparison.Ordinal);
        Assert.InRange(error.Message.Length, 1, 300);
    }

    [Fact]
    public void A_file_cut_anywhere_is_malformed()
    {
        byte[] content = Decode(P256);
        for (int length = 0; length < content.Length; length++)
        {
            SshKeyException error = Refusal(Armour(content[..length]));
            if (error.Reason != SshKeyError.Malformed)
            {
                Assert.Fail($"The content cut to {length} of {content.Length} bytes: {error}");
            }
        }

        byte[] text = Bytes(P256);
        for (int length = 0; length < text.Length; length++)
        {
            SshKeyException error = Refusal(text[..length]);
            if (error.Reason != SshKeyError.Malformed)
            {
                Assert.Fail($"The text cut to {length} of {text.Length} bytes: {error}");
            }
        }
    }

    // A changed bit is found, or it was one of the comment, or, in an RSA key, one that the platform does without. Whatever loads
    // signs for the public half that the file shows, and nothing but an SshKeyException comes out.
    [Theory]
    [InlineData("ed25519", 1)]
    [InlineData("nistp256", 3)]
    [InlineData("rsa of 1024 bits", 11)]
    public void A_changed_bit_never_makes_another_key(string name, int stride)
    {
        (string text, string publicKey) = Plain[name];
        byte[] content = Decode(text);
        int refused = 0;
        for (int i = 0; i < content.Length; i += stride)
        {
            byte[] changed = [.. content];
            changed[i] ^= (byte)(1 << (i % 8));
            SshPrivateKey key;
            try
            {
                key = SshPrivateKey.Parse(Armour(changed));
            }
            catch (SshKeyException)
            {
                refused++;
                continue;
            }

            using (key)
            {
                Assert.True(key.PublicKey.ToString() == publicKey, $"bit {i % 8} of byte {i} made {key.PublicKey}");
                AssertSigns(key, publicKey);
            }
        }

        Assert.InRange(refused, content.Length / stride / 2, content.Length);
    }

    // Each row would derive a key if it were not refused, and the last ones for days.
    [Theory]
    [InlineData(16, 0u, 2_048, SshKeyError.Malformed)]
    [InlineData(0, 1u, 2_048, SshKeyError.Malformed)]
    [InlineData(16, 2_049u, 2_048, SshKeyError.TooLarge)]
    [InlineData(16, uint.MaxValue, 2_048, SshKeyError.TooLarge)]
    [InlineData(16, 0x80000000u, 1_073_741_824, SshKeyError.TooLarge)]
    [InlineData(16, 2u, 1, SshKeyError.TooLarge)]
    public void What_a_file_asks_of_bcrypt_is_judged_before_it_is_done(int salt, uint rounds, int limit, SshKeyError reason)
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        var limits = new RemoteLimits { MaxKeyDerivationRounds = limit };
        SshKeyException error = Refusal(EncryptedParts(Options(salt, rounds)).Write(), passphrase, limits);
        Assert.Equal(reason, error.Reason);
        if (reason == SshKeyError.TooLarge)
        {
            string expected = string.Create(CultureInfo.InvariantCulture, $"MaxKeyDerivationRounds is {limit};");
            Assert.Contains(expected, error.Message, StringComparison.Ordinal);
            Assert.Contains(rounds.ToString(CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void As_many_rounds_as_the_limit_are_within_it()
    {
        // Only the passphrase is missing.
        Assert.Equal(SshKeyError.PassphraseRequired, Refusal(EncryptedParts(Options(16, 2_048)).Write()).Reason);

        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        var limits = new RemoteLimits { MaxKeyDerivationRounds = 1 };
        using SshPrivateKey key = SshPrivateKey.Parse(Bytes(Aes256Ctr), passphrase, limits);
        Assert.Equal(Ed25519Public, key.PublicKey.ToString());
    }

    // As many rounds as the default limit allows take seconds, and this ends in time only if the token is read among them.
    [Fact(Timeout = 10_000)]
    public void A_cancelled_token_stops_bcrypt()
    {
        byte[] file = EncryptedParts(Options(16, 2_048)).Write();
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        OperationCanceledException error = Assert.ThrowsAny<OperationCanceledException>(() =>
            OpenSshKeyFile.Read(file, passphrase, RemoteLimits.Default, source.Token).Dispose()
        );
        Assert.Equal(source.Token, error.CancellationToken);
    }

    [Fact]
    public void Options_of_bcrypt_that_end_early_or_go_on_are_malformed()
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        byte[] options = Options(16, 1);
        Assert.Equal(SshKeyError.Malformed, Refusal(EncryptedParts(options[..^1]).Write(), passphrase).Reason);
        Assert.Equal(SshKeyError.Malformed, Refusal(EncryptedParts([.. options, 0]).Write(), passphrase).Reason);
        Assert.Equal(SshKeyError.Malformed, Refusal(EncryptedParts([]).Write(), passphrase).Reason);
    }

    // The tag stands behind the section, outside its length, and ends the file.
    [Theory]
    [InlineData("aes256-gcm@openssh.com")]
    [InlineData("chacha20-poly1305@openssh.com")]
    public void A_tag_that_does_not_hold_reads_as_a_wrong_passphrase(string name)
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        byte[] content = Decode(Encrypted[name]);
        foreach (Index at in new[] { ^1, ^17 })
        {
            byte[] changed = [.. content];
            changed[at] ^= 1;
            Assert.Equal(SshKeyError.WrongPassphrase, Refusal(Armour(changed), passphrase).Reason);
        }

        Assert.Equal(SshKeyError.Malformed, Refusal(Armour(content[..^16]), passphrase).Reason);
        Assert.Equal(SshKeyError.Malformed, Refusal(Armour(content[..^1]), passphrase).Reason);
        Assert.Equal(SshKeyError.Malformed, Refusal(Armour([.. content, 0]), passphrase).Reason);
    }

    // A cipher without a tag shows a wrong passphrase in the two check numbers alone. Behind them the file is damaged.
    [Fact]
    public void What_does_not_parse_behind_equal_check_numbers_is_malformed()
    {
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        byte[] content = Decode(Aes256Ctr);

        // The last byte of the section is the last one of the padding, and in counter mode a changed bit changes that bit alone.
        content[^1] ^= 1;
        Assert.Equal(SshKeyError.Malformed, Refusal(Armour(content), passphrase).Reason);
    }

    [Fact]
    public void No_buffer_is_sized_from_a_length_that_the_file_only_claims()
    {
        byte[] content = Decode(Ed25519);
        List<long> requested = [];
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            // Where the lengths of the cipher's name, the derivation's, its options, the public half and the private section
            // stand.
            foreach (int at in new[] { 15, 23, 31, 39, 94 })
            {
                foreach (uint length in new[] { 0x7FFFFFFFu, 0xFFFFFFFFu, (uint)content.Length })
                {
                    byte[] changed = [.. content];
                    BinaryPrimitives.WriteUInt32BigEndian(changed.AsSpan(at), length);
                    Assert.Equal(SshKeyError.Malformed, Refusal(Armour(changed)).Reason);
                }
            }
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.NotEmpty(requested);
        Assert.InRange(requested.Max(), 1, 2 * content.Length);
    }

    // A login asks a file for its public half before it loads it, and goes on with the next file whatever this one is.
    [Fact]
    public void A_damaged_file_shows_nothing_and_throws_nothing()
    {
        byte[][] damaged =
        [
            new Parts { Magic = "openssh-key-v2\0", Cipher = "aes256-ctr" }.Write(),
            new Parts { Count = 2, Cipher = "aes256-ctr" }.Write(),
            Armour(Decode(Aes256Ctr)[..60]),
            Armour([]),
            [],
        ];
        foreach (byte[] file in damaged)
        {
            Assert.Null(OpenSshKeyFile.ReadPublicHalf(file, RemoteLimits.Default));
            Assert.Null(SshPrivateKey.ReadPublicHalf(file, RemoteLimits.Default));
            Assert.False(OpenSshKeyFile.IsEncrypted(file));
        }

        Assert.Null(OpenSshKeyFile.ReadPublicHalf(new Parts { PublicBlob = [1] }.Write(), RemoteLimits.Default));

        // A type this module does not know is shown, and is known not to be supported.
        SshPublicKey? unknown = OpenSshKeyFile.ReadPublicHalf(
            new Parts { PublicBlob = Text("ssh-dss") }.Write(),
            RemoteLimits.Default
        );
        Assert.Equal("ssh-dss", unknown?.KeyType);
        Assert.False(unknown?.IsSupported);
    }

    internal static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    // A file as ssh-keygen writes it for one of OpenSshKey's security keys. The section of an encrypted one is no ciphertext, and
    // it asks for more rounds than the limit allows: the file has to be refused before anybody looks at either.
    internal static byte[] SecurityKeyFile(string type, bool isEncrypted) =>
        SecurityKeyFile(type == SkEd25519 ? OpenSshKey.SecurityKeyEd25519.Blob : OpenSshKey.SecurityKeyP256.Blob, isEncrypted);

    // The same for any security key.
    internal static byte[] SecurityKeyFile(byte[] blob, bool isEncrypted)
    {
        byte[] handle = [.. Enumerable.Repeat((byte)0x48, 64)];
        byte[] section =
        [
            .. Number(7),
            .. Number(7),
            // The public half again, and then the flags of a touch, the handle, a reserved string and the comment.
            .. blob,
            1,
            .. Field(handle),
            .. Field([]),
            .. Text(Comment),
        ];
        int padding = 15 - ((section.Length + 15) % 16);
        section = [.. section, .. Enumerable.Range(1, padding).Select(i => (byte)i)];
        Parts parts = isEncrypted ? EncryptedParts(Options(salt: 16, rounds: 1_000_000)) : new Parts();
        return (parts with { PublicBlob = blob, Section = section }).Write();
    }

    // The same file with one bit changed at a place of its decoded content.
    internal static string Damaged(string file, Index at)
    {
        byte[] content = Decode(file);
        content[at] ^= 1;
        return PemEncoding.WriteString("OPENSSH PRIVATE KEY", content);
    }

    // The key makes each signature its type allows, and the public half from the .pub file takes it for this message only.
    internal static void AssertSigns(SshPrivateKey key, string publicKey)
    {
        SshPublicKey verifier = SshPublicKey.Parse(publicKey);
        Assert.NotEmpty(verifier.SignatureAlgorithms);
        foreach (SshSignatureAlgorithm algorithm in verifier.SignatureAlgorithms)
        {
            byte[] signature = key.Sign(algorithm, "a message"u8);
            Assert.True(verifier.Verify(algorithm, "a message"u8, signature), $"{algorithm}");
            Assert.False(verifier.Verify(algorithm, "another message"u8, signature), $"{algorithm}");
        }
    }

    private static SshKeyException Refusal(byte[] file, RemoteSecret? passphrase = null, RemoteLimits? limits = null) =>
        Assert.Throws<SshKeyException>(() => SshPrivateKey.Parse(file, passphrase, limits).Dispose());

    private static byte[] Decode(string file) => Convert.FromBase64String(file[PemEncoding.Find(file).Base64Data]);

    private static byte[] Armour(byte[] content) => Bytes(PemEncoding.WriteString("OPENSSH PRIVATE KEY", content));

    // A file that is encrypted as far as its clear part goes. Nobody gets to what the section holds.
    private static Parts EncryptedParts(byte[] options) =>
        new()
        {
            Cipher = "aes256-ctr",
            Kdf = "bcrypt",
            KdfOptions = options,
            Section = new byte[160],
        };

    // The P-256 key, whose private number stands in front of the comment and the padding, with this point beside it.
    private static Parts EcdsaParts(byte[] point) =>
        new()
        {
            PublicBlob = SshPublicKey.Parse(P256Public).Blob.ToArray(),
            Fields =
            [
                .. Number(7),
                .. Number(7),
                .. Text("ecdsa-sha2-nistp256"),
                .. Text("nistp256"),
                .. Field(point),
                .. Field(Decode(P256).AsSpan()[^60..^28]),
                .. Text(""),
            ],
        };

    private static byte[] Options(int salt, uint rounds) => [.. Field(new byte[salt]), .. Number(rounds)];

    private static byte[] Blob(byte[] publicKey) => [.. Text("ssh-ed25519"), .. Field(publicKey)];

    // An SSH string: its length in four bytes, the highest first, and its bytes.
    private static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    private static byte[] Text(string value) => Field(Encoding.UTF8.GetBytes(value));

    private static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    // The parts of a file in PROTOCOL.key's order, each of which a test can change. Left as they are, they make a good one.
    private sealed record Parts
    {
        public string Magic { get; init; } = "openssh-key-v1\0";

        public string Cipher { get; init; } = "none";

        public string Kdf { get; init; } = "none";

        public byte[] KdfOptions { get; init; } = [];

        public uint Count { get; init; } = 1;

        public byte[] PublicBlob { get; init; } = Blob(RfcPublicKey);

        // The first one is 7.
        public uint SecondCheck { get; init; } = 7;

        public string Type { get; init; } = "ssh-ed25519";

        public byte[] FirstCopy { get; init; } = RfcPublicKey;

        public byte[] Seed { get; init; } = RfcSeed;

        public byte[] SecondCopy { get; init; } = RfcPublicKey;

        public byte[] Comment { get; init; } = "made by a test"u8.ToArray();

        // Null for the fields of an Ed25519 key that the members above make.
        public byte[]? Fields { get; init; }

        // Null for as many bytes as fill the last block of eight.
        public byte[]? Padding { get; init; }

        // Null for the fields and the padding.
        public byte[]? Section { get; init; }

        public byte[] Tag { get; init; } = [];

        public byte[] Write()
        {
            byte[] fields =
                Fields
                ??
                [
                    .. Number(7),
                    .. Number(SecondCheck),
                    .. Text(Type),
                    .. Field(FirstCopy),
                    .. Field([.. Seed, .. SecondCopy]),
                    .. Field(Comment),
                ];
            byte[] padding = Padding ?? [.. Enumerable.Range(1, 7 - ((fields.Length + 7) % 8)).Select(i => (byte)i)];
            byte[] section = Section ?? [.. fields, .. padding];
            return Armour([
                .. Encoding.ASCII.GetBytes(Magic),
                .. Text(Cipher),
                .. Text(Kdf),
                .. Field(KdfOptions),
                .. Number(Count),
                .. Field(PublicBlob),
                .. Field(section),
                .. Tag,
            ]);
        }
    }

    internal const string Ed25519Public = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIbtXYVR5Q+cly6COKaEdCnex+lIDbj";

    internal const string Ed25519 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
        QyNTUxOQAAACABtEgeWirnanhyG7V2FUeUPnJcugjimhHQp3sfpSA24wAAAJghgUS5IYFE
        uQAAAAtzc2gtZWQyNTUxOQAAACABtEgeWirnanhyG7V2FUeUPnJcugjimhHQp3sfpSA24w
        AAAEDCh9aMkoaqRHfwVVvwRE3GGHZwHyTIEQ8ZofzULOm/3wG0SB5aKudqeHIbtXYVR5Q+
        cly6COKaEdCnex+lIDbjAAAAEmRhcmtyYWlzZSB0ZXN0IGtleQECAw==
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string P256Public =
        "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBHPt16bwmaK4QaOnhBIrKj6DtjcHg57K7oNnGO"
        + "+fFer1hJtPuU6zUAXQSSjDlvw3vf7clJUMSH/VSplMlPpvDyQ=";

    internal const string P256 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAaAAAABNlY2RzYS
        1zaGEyLW5pc3RwMjU2AAAACG5pc3RwMjU2AAAAQQRz7dem8JmiuEGjp4QSKyo+g7Y3B4Oe
        yu6DZxjvnxXq9YSbT7lOs1AF0Ekow5b8N73+3JSVDEh/1UqZTJT6bw8kAAAAsNXDornVw6
        K5AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBHPt16bwmaK4QaOn
        hBIrKj6DtjcHg57K7oNnGO+fFer1hJtPuU6zUAXQSSjDlvw3vf7clJUMSH/VSplMlPpvDy
        QAAAAgSP3f5cC22RtIPpUsywKdgIKtCYu4Vok7aT+WgvXPn/EAAAASZGFya3JhaXNlIHRl
        c3Qga2V5AQIDBAUG
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string P384Public =
        "ecdsa-sha2-nistp384 AAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAAAIbmlzdHAzODQAAABhBNplGJRL6eci1f5AZ9udqyO2bgP0T5FOHrN/UW"
        + "BKLjfW86L6bF5WULXiH0eaIf39jlK/4Z6wyRRDphfFF6ApM7KzWe9HrHjmJZ15fNXXhbFzIesvLUWX86H9So0wCCu2Fg==";

    internal const string P384 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAiAAAABNlY2RzYS
        1zaGEyLW5pc3RwMzg0AAAACG5pc3RwMzg0AAAAYQTaZRiUS+nnItX+QGfbnasjtm4D9E+R
        Th6zf1FgSi431vOi+mxeVlC14h9HmiH9/Y5Sv+GesMkUQ6YXxRegKTOys1nvR6x45iWdeX
        zV14WxcyHrLy1Fl/Oh/UqNMAgrthYAAADgWCQHGlgkBxoAAAATZWNkc2Etc2hhMi1uaXN0
        cDM4NAAAAAhuaXN0cDM4NAAAAGEE2mUYlEvp5yLV/kBn252rI7ZuA/RPkU4es39RYEouN9
        bzovpsXlZQteIfR5oh/f2OUr/hnrDJFEOmF8UXoCkzsrNZ70eseOYlnXl81deFsXMh6y8t
        RZfzof1KjTAIK7YWAAAAMBEZMXV1m0/IMQzT1Z63FnkF5Q2hKE0c/2mjvqsbITs9V4cfG6
        4Uyho2LLPEO/V97QAAABJkYXJrcmFpc2UgdGVzdCBrZXkBAgMEBQY=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string P521Public =
        "ecdsa-sha2-nistp521 AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAAAIbmlzdHA1MjEAAACFBAGmLeNUHFaXBEdrx/0clKjKuWcYdvbp7Y8OTo"
        + "63QYc8RHQuZsP3CtgIg7b36W56URRK8O22/AhnvGSBZEdTsHkzuQCggHZXw19NoaUX1Nh9bwof8a3J7NVctsxNJibpHvtRbReZrutkee05ZjsG"
        + "6iNsbWGskUurC1rGRVSShWb+Us5Z/A==";

    internal const string P521 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAArAAAABNlY2RzYS
        1zaGEyLW5pc3RwNTIxAAAACG5pc3RwNTIxAAAAhQQBpi3jVBxWlwRHa8f9HJSoyrlnGHb2
        6e2PDk6Ot0GHPER0LmbD9wrYCIO29+luelEUSvDttvwIZ7xkgWRHU7B5M7kAoIB2V8NfTa
        GlF9TYfW8KH/GtyezVXLbMTSYm6R77UW0Xma7rZHntOWY7BuojbG1hrJFLqwtaxkVUkoVm
        /lLOWfwAAAEQTtGgVE7RoFQAAAATZWNkc2Etc2hhMi1uaXN0cDUyMQAAAAhuaXN0cDUyMQ
        AAAIUEAaYt41QcVpcER2vH/RyUqMq5Zxh29untjw5OjrdBhzxEdC5mw/cK2AiDtvfpbnpR
        FErw7bb8CGe8ZIFkR1OweTO5AKCAdlfDX02hpRfU2H1vCh/xrcns1Vy2zE0mJuke+1FtF5
        mu62R57TlmOwbqI2xtYayRS6sLWsZFVJKFZv5Szln8AAAAQgFSaecpEMJy1Znf7hnm36tW
        Fg3F0u+E/9dEx950I9MFYoghn8/oYp7SyMsL2c8bLc/MWEjBeJB6o2OS3HH84mq6iAAAAB
        JkYXJrcmFpc2UgdGVzdCBrZXk=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Rsa1024Public =
        "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAAAgQD1cPuUnHwWtOfp+kNcpq2pozutORm/QXIH4lA4Y/S0EvotE3G6sM/uH376ajEUSCZS6wCFs3"
        + "TmSvDqgz4r5kqO7sQPyE07I9dtP8Cd41KqDPuwoIAoxxAqYDAngfNKSAZmiNjkOm7PDZa57H6lUAjBn95wsKU/tq+1TvdeF6ekJw==";

    internal const string Rsa1024 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAlwAAAAdzc2gtcn
        NhAAAAAwEAAQAAAIEA9XD7lJx8FrTn6fpDXKatqaM7rTkZv0FyB+JQOGP0tBL6LRNxurDP
        7h9++moxFEgmUusAhbN05krw6oM+K+ZKju7ED8hNOyPXbT/AneNSqgz7sKCAKMcQKmAwJ4
        HzSkgGZojY5Dpuzw2Wuex+pVAIwZ/ecLClP7avtU73XhenpCcAAAIIbgrF724Kxe8AAAAH
        c3NoLXJzYQAAAIEA9XD7lJx8FrTn6fpDXKatqaM7rTkZv0FyB+JQOGP0tBL6LRNxurDP7h
        9++moxFEgmUusAhbN05krw6oM+K+ZKju7ED8hNOyPXbT/AneNSqgz7sKCAKMcQKmAwJ4Hz
        SkgGZojY5Dpuzw2Wuex+pVAIwZ/ecLClP7avtU73XhenpCcAAAADAQABAAAAgQDCsCFPa6
        VemZdQWKywRKKCajG/IQkUVYRvToxVfqwvXtJFiSPwc6or953QYwWVUfncUf6zD3uN5Soe
        y4Y4ak7+bhqEksL3WVlRCa9w3Ay7x75UH03i5Su7R+9lBFSVxrvZqNK6Czy8a4Mt6dxCkT
        HrLqWGq97JGP0skHBvrtOoMQAAAEAF3czj7S3zjmssGDS2QohwCrbKHvBnuKRDbezVJRPj
        /5a6ww5A7IgxBFwp+P59AYXGOFSzgm8nLS+bziCWsjClAAAAQQD/A7icq+YNAFxNcS88S4
        1WLbN66ykmYI2IkvQOTSiFAWTUm0GQZFN+hGxwCBGwagdN2Cj7uN0hXnrspc6n92upAAAA
        QQD2Y8qFPll0qImi12APCkPCEQHK26O07C6HvEKQ/vlmJ7y5KxSfSDF2snwRGnY6GWAgHb
        5npVqzREnnLnj/vPNPAAAAEmRhcmtyYWlzZSB0ZXN0IGtleQ==
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Rsa2047Public =
        "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAHvuy6Q0aImgb16IEyjsGeUouOLTbDsNg7NDoThu8gmW5/a+7EwlAvNo+HK5Qhizyqv1K3xh49"
        + "9voKvEzP9cL6wlJ3DuUgvkge0PlUl1EthleDoppIg+tw2H9EzFHuJfxmQrU90WrgTz742MhcqkvGH1n56lJoyYUm6/e70+AZDQxarFWnWdMef8"
        + "yQBIsAXAtyZDI/CS1DG+NeQNE6gW8FujiHaNpeCRcsZMPQ43Wdsmp5B03+eJ8kf7YR5O81+YV3aqIQtloe9eR+iJ01V9iuVwe0iwNRkxO/rTQX"
        + "pyy6uiEzzOEP0GWD0+mFLJZSt/Np3Zl00OJlX4K/JEAzB3YfM=";

    internal const string Rsa2047 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFgAAAAdzc2gtcn
        NhAAAAAwEAAQAAAQB77sukNGiJoG9eiBMo7BnlKLji02w7DYOzQ6E4bvIJluf2vuxMJQLz
        aPhyuUIYs8qr9St8YePfb6CrxMz/XC+sJSdw7lIL5IHtD5VJdRLYZXg6KaSIPrcNh/RMxR
        7iX8ZkK1PdFq4E8++NjIXKpLxh9Z+epSaMmFJuv3u9PgGQ0MWqxVp1nTHn/MkASLAFwLcm
        QyPwktQxvjXkDROoFvBbo4h2jaXgkXLGTD0ON1nbJqeQdN/nifJH+2EeTvNfmFd2qiELZa
        HvXkfoidNVfYrlcHtIsDUZMTv600F6csurohM8zhD9Blg9PphSyWUrfzad2ZdNDiZV+Cvy
        RAMwd2HzAAADyP9zqOT/c6jkAAAAB3NzaC1yc2EAAAEAe+7LpDRoiaBvXogTKOwZ5Si44t
        NsOw2Ds0OhOG7yCZbn9r7sTCUC82j4crlCGLPKq/UrfGHj32+gq8TM/1wvrCUncO5SC+SB
        7Q+VSXUS2GV4OimkiD63DYf0TMUe4l/GZCtT3RauBPPvjYyFyqS8YfWfnqUmjJhSbr97vT
        4BkNDFqsVadZ0x5/zJAEiwBcC3JkMj8JLUMb415A0TqBbwW6OIdo2l4JFyxkw9DjdZ2yan
        kHTf54nyR/thHk7zX5hXdqohC2Wh715H6InTVX2K5XB7SLA1GTE7+tNBenLLq6ITPM4Q/Q
        ZYPT6YUsllK382ndmXTQ4mVfgr8kQDMHdh8wAAAAMBAAEAAAEABPbGn1geC80qSM4Ifm4e
        h2g/J46yWhcrfEWsMnd3KF0sA10YV+BvotJEiUvUUur4pjSWvk+pceylsdubHmtR2YJPdx
        2EmcdYUOd74kpXK+W8kA/U8EQazubwKRcIKqcNaju2Czf6VmZy5OeJAFni1cWh1BfnWGBN
        hPQUf7r5ExTKfAf49DBNaHwnVJhMw0+wtKmRkLHA+QsLBDZPwtTRPo+Q+7D5roAvuJZ/OI
        r63nr5BWNO5y8QzBq2h792AO4y37npf0JPtT7yRJgZa9jOg/VXimn7099iVMeaBYrdPe3U
        KzLV4xNCPM5RJBA16ZKQTMuBTgJtfmdZmnXZeTbqeQAAAIEAjJxKuZJwdnpfBkBxyrHCYc
        miA4PZpYrqn5JIWYQ2TjaNa8cwDsaejlV9lau9puUh9uunTnqlSXsYwSO3qBlXxTW1/BK/
        pbY2xxFAfh3IW7MlX8DnDa5tbPKtqGv48Q7atQ8Y6hAKA8xTTTw21uTbCWPj9zPQuqJIbk
        8usDnT1bcAAACBAP1fqcf5ggB2QOeMrybkTifXC0Y0EIniGENnBuRsJl6dBI6JRhbvcyuA
        xf+V4Z7SwZuq2z7awrKyXkx5oBB1D5EBiWwYVbiLonabeowb9cBuBagCIpL0Fb/xf/Evut
        NZqXkNkzPGw0ELklIPWtiuXDpXFoWEhEm0JxQ+ghZyBP8nAAAAgH03p+kR+a8sVvYmsIQx
        4oP2WOePhPS0fH5o//ISoXhZ/rENLIIFtWsurrssowbchkDRL36sbYc/c0dPi7Rb70q1Bt
        db0kekCRqWEbb+BMf0KgVUQMLUVkWBMFJsYB9Amt9TgiVKb271i1ENLKADxUcKzcmQx+94
        e15T8em25kZVAAAAEmRhcmtyYWlzZSB0ZXN0IGtleQEC
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes128Ctr = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczEyOC1jdHIAAAAGYmNyeXB0AAAAGAAAABBX0KkJiq
        qU3MNTm4LnZOEPAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoGvcUHnsP954GRoB9XF4G0UWswIA4uc6vMwaZw
        eInprQfVhstUR/LBqus3bDP1iBtlxSjRvudNHUFN78OOx1S7hPMNH1XkjIYl/yJKrsgOT3
        z9TFPmg5gWoOO8vvrRmf1N6B3WtQJc9azh/ZyVFlS4oJ8sE57zFFUIUVYWkOzwQ2Qh08ll
        xfGwFfgpQTGpBsUSdSxiLokV7rxAyRUo4hwK8=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes192Ctr = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczE5Mi1jdHIAAAAGYmNyeXB0AAAAGAAAABDS642Jz3
        rbq+p3C+Ix7iQYAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoPPKB2L+eII6z6yhHAYAXRdGSP6Zdq0MP4TG5N
        pMLjmgDSkvlcXMewDYA/gxBP89Xl/loiR9NX3e8LXxbc2Xz/SqjTjsw+coZsw6f3d/+5kD
        rgunYVT1YfJuLCcjHlZ6PvaynMBGWZ6Hl5N9FGpw/cYPvGm7RJjRjyQtcGRzabe8PMb+/6
        vU4wiPfN8gkNUnufBwlA7+MtnfBMy6PoGg5ZU=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes256Ctr = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczI1Ni1jdHIAAAAGYmNyeXB0AAAAGAAAABDttVAYDQ
        yrbOJRIW0CH+2qAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoMzU++D2iLxe88I+KuabJGgy6LIIBCfPKMDoBY
        wefTBtbRfJXE4NBBQ9WHLBK9wgzC8FAY+xWD+fjk8KUXclFPM/waaKeM1CeIWxgqZgmpEn
        JomG9MQXRC0Q3N231Kxa94bNJjJktiMygRa/4lsOeJMINzF+sXprV5BJ/7+YpRHtfWTERU
        tIG78FzIhvrJjuVqD7L4QKxVDweKfo+FMIxLQ=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes128Cbc = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczEyOC1jYmMAAAAGYmNyeXB0AAAAGAAAABB8rd3510
        iZGfx5awrNxbVoAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoBq5yBB5KUpTG5TGN8ZuVlwQCjSHJll/1gu59M
        3/JdbU2kaCXgtBsp1D1FjbqYEvxz7H2mBSgXTFROlskn1mOtpj9J+FCjw+ykWzcCMV4h+2
        vq/pme8jMU1G64RkPXFfR818K2QQm6i3JLAqW6cfFGqT/JJhKqGTYcQ3LlwUGbogHs4N65
        lj6IsNhL162zbiwv2UvWLRjlHVgL6UT4+i9EY=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes192Cbc = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczE5Mi1jYmMAAAAGYmNyeXB0AAAAGAAAABAjQHVuVQ
        XHzrRDCEbGX2eIAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoJUh+m99Ez3vw2UNzD91tlOuk4EM31mIy5Xj3O
        km1UZJSPmStBb7pNAiL8cKo++bZB1PR3tZ8rfu0BSGPi/SC0Wrumyfbm9McvR63ZBIaNtB
        pBnyu9JqCXBVbHiSAp80woorhJvrQuAu/sK4LmK3t1cGJ3Et0y2rHX8tyP9EPaerspdBst
        7NidDjYXsU6vSvzbdOdOP+9E/JYFNiAyX9VZ4=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes256Cbc = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACmFlczI1Ni1jYmMAAAAGYmNyeXB0AAAAGAAAABDmIl0IUG
        pmrteLQIZKcyugAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIAG0SB5aKudqeHIb
        tXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoGK0hHEZjM0hxblwmmFhwxbwSz1mwZkHP2Kl4h
        yNs8WL05MeJBJgahYcj9mSEP1AQSjBqxo77KvMVvuCbIvLApaTwkldDbk4DHI7iFsrY9UB
        jLm72U9zN39R5gdKQVThi17hGpkWJrl5t9ARNebypvlgP7neZelUfvDvcL/mNXVAO97aMI
        qgDurpWE0gTFddUCBa0FvTtqFeTqeYJdjyKV8=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes128Gcm = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAAFmFlczEyOC1nY21Ab3BlbnNzaC5jb20AAAAGYmNyeXB0AA
        AAGAAAABD0ftJeleKQdIr0JpXWfqexAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAA
        IAG0SB5aKudqeHIbtXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoCy9smZLBPoKJjnml/hSY8
        itvW4Qo+SSu3aTlSzOOXLxTPyXMnknQnekuXJFtu+Oow02Tojf9BUpie16m2lY8ceAnERa
        IT3J+CuYPi4nTXIHilQoQIXzOCU0CoOqdklL3LOzB7y1KgPrWC7oQ2VHarDmUuhxM9hd2Z
        g3HQOZImjk1O9FKwvf9mUVI+8gH+finLH42I8mKBBpd7ci5yTjL4h0jel8Si+T+np57ybU
        q2Pj
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string Aes256Gcm = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAAFmFlczI1Ni1nY21Ab3BlbnNzaC5jb20AAAAGYmNyeXB0AA
        AAGAAAABDcVYkP9jGx9iqVVZKD2KbAAAAAAQAAAAEAAAAzAAAAC3NzaC1lZDI1NTE5AAAA
        IAG0SB5aKudqeHIbtXYVR5Q+cly6COKaEdCnex+lIDbjAAAAoME8nGFmQnc8fHfmWm3dNP
        Bv3nbAQsUwVwvcK8ZcGjEivLfAFDkH3PHFXcopIgQx9yH01Qg66zxyGcLMPy1lJJ9vBmgM
        Ohgfp8ntLkGu2mk9M86h9uTck56iYOE3/L2WuTTK/nUg8obi+mCuy0TrrH6ZjOK8y8eLfe
        F+6UB6c0YDRvNlOJjEb3qtFUJYDtSi9JKsfJhaiqy5mBbGNpCqGFvk1oOIwdr60OKXreg/
        SPcD
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string ChaCha20Poly1305 = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAAHWNoYWNoYTIwLXBvbHkxMzA1QG9wZW5zc2guY29tAAAABm
        JjcnlwdAAAABgAAAAQjZPYoXOhBBH1LKSpL/EQMQAAAAEAAAABAAAAMwAAAAtzc2gtZWQy
        NTUxOQAAACABtEgeWirnanhyG7V2FUeUPnJcugjimhHQp3sfpSA24wAAAJiqfrmKF+wRzU
        p/GqOVPPF7kyEyfn9FA3h4qR4w8RAFdmtNdrlb9+vJPttWQge7+fDmXZCSrB0LszL74wqL
        NjS7QBCiBCasJNyLqk63wMBxUmpi2iy80HYoZNViQ2dW6/3gz+0Yhc69XDMhVNnbfJX4gJ
        kUGq9egfJhHeXqgO9oqkTZtK3ld2YQheMEE+DtufVwPydN3Q7YVd2X4Hb1q09flr/F5NX3
        A5Y=
        -----END OPENSSH PRIVATE KEY-----
        """;

    internal const string TripleDes = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAACDNkZXMtY2JjAAAABmJjcnlwdAAAABgAAAAQV3l31rcilM
        enuI7aHlG9XQAAAAEAAAABAAAAMwAAAAtzc2gtZWQyNTUxOQAAACABtEgeWirnanhyG7V2
        FUeUPnJcugjimhHQp3sfpSA24wAAAJhhuIpLcLKM4/al7zzu0SvMOjxtX8fcMRwAvAx4DN
        1dCgJL/O45jaPdmI9LKoM0p+YyZiGv7sY1d9f9iMCqfSYKb/lw+X5jSxzWjZzGfZq0IX8H
        wBi3VuUZIstraCg+uVoh0sBDo1jCD/g2VO52dEuyTpA9cqKyG/RpqE3f6FxfuqX2pTwYuK
        ZJyzZ0DlGeQETJH3ofcjqOmw==
        -----END OPENSSH PRIVATE KEY-----
        """;
}
