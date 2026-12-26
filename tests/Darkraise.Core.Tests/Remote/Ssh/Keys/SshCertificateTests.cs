using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// What a certificate says and which bytes are none, after OpenSSH's PROTOCOL.certkeys. Whom one vouches for is asked in
// CertificateCheckTests.
public sealed class SshCertificateTests
{
    private const string SkEcdsa = "sk-ecdsa-sha2-nistp256@openssh.com";
    private const string Webauthn = "webauthn-sk-ecdsa-sha2-nistp256@openssh.com";

    private static readonly SshPublicKey Key = SshPublicKey.Parse(OpenSshKey.Ed25519.Line);
    private static readonly SshPrivateKey Authority = PeerKeys.Ed25519Host;

    // Everything an authority can sign with. The two security keys say that nobody touched them, which counts for nothing here.
    private static readonly (SshPrivateKey Key, SshSignatureAlgorithm Algorithm)[] Authorities =
    [
        (PeerKeys.Ed25519Host, SshSignatureAlgorithm.Ed25519),
        (PeerKeys.EcdsaP256Host, SshSignatureAlgorithm.EcdsaNistP256),
        (PeerKeys.EcdsaP384Host, SshSignatureAlgorithm.EcdsaNistP384),
        (PeerKeys.EcdsaP521Host, SshSignatureAlgorithm.EcdsaNistP521),
        (PeerKeys.RsaHost, SshSignatureAlgorithm.RsaSha512),
        (PeerKeys.RsaHost, SshSignatureAlgorithm.RsaSha256),
        (
            SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519, flags: 0),
            SshSignatureAlgorithm.SecurityKeyEd25519
        ),
        (
            SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, flags: 0),
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
        ),
    ];

    [Fact]
    public void Certificates_of_ssh_keygen_say_what_it_prints_of_them()
    {
        foreach (OpenSshCertificate sample in OpenSshCertificate.All)
        {
            string name = sample.Key.Line.Split(' ')[0];
            SshCertificate certificate = SshCertificate.Parse(sample.Line);

            Assert.Equal(SshPublicKey.Parse(sample.Key.Line), certificate.Key);
            Assert.Equal((name, sample.Key.Fingerprint), (name, certificate.Key.Fingerprint));
            Assert.Equal((name, sample.Authority), (name, certificate.Authority.Fingerprint));
            Assert.True(certificate.AuthorityAlgorithm == sample.AuthorityAlgorithm, name);
            Assert.True(certificate.IsSignatureVerified, name);
            Assert.Equal((name, sample.Role), (name, certificate.Role));
            Assert.Equal((name, sample.KeyId), (name, certificate.KeyId));
            Assert.Equal((name, sample.Serial), (name, certificate.Serial));
            Assert.Equal(sample.Principals, certificate.Principals);
            Assert.Equal(sample.CriticalOptions, certificate.CriticalOptions);
            Assert.Equal((name, sample.ValidAfter), (name, certificate.ValidAfter));
            Assert.Equal((name, sample.ValidBefore), (name, certificate.ValidBefore));
            Assert.Equal(sample.Blob, certificate.Blob.ToArray());
        }
    }

    [Fact]
    public void A_key_of_each_type_is_certified_by_an_authority_of_each_type()
    {
        foreach ((SshPrivateKey authority, SshSignatureAlgorithm algorithm) in Authorities)
        {
            foreach (OpenSshKey sample in OpenSshKey.All)
            {
                SshPublicKey key = SshPublicKey.Parse(sample.Line);
                SshCertificate certificate = new CertificateBuilder(key, authority) { SignsWith = algorithm }.Certificate();

                string name = $"{key.KeyType} by {algorithm}";
                Assert.True(certificate.IsSignatureVerified, name);
                Assert.True(certificate.AuthorityAlgorithm == algorithm, name);
                Assert.Equal((name, key), (name, certificate.Key));
                Assert.Equal((name, authority.PublicKey), (name, certificate.Authority));
            }
        }
    }

    [Fact]
    public void The_types_are_those_of_OpenSSH_and_hold_no_plain_key()
    {
        string[] expected =
        [
            "ssh-ed25519-cert-v01@openssh.com",
            "ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "ecdsa-sha2-nistp384-cert-v01@openssh.com",
            "ecdsa-sha2-nistp521-cert-v01@openssh.com",
            "ssh-rsa-cert-v01@openssh.com",
            "sk-ssh-ed25519-cert-v01@openssh.com",
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), SshCertificate.KeyTypes.Order(StringComparer.Ordinal));

        string[] samples = [.. OpenSshCertificate.All.Select(sample => sample.Line.Split(' ')[0])];
        Assert.Equal(expected.Order(StringComparer.Ordinal), samples.Order(StringComparer.Ordinal));
    }

    // A refused host key says its size to the owner of the device. That of the authority would send them to the wrong key.
    [Fact]
    public void The_size_of_a_short_authority_is_not_taken_for_that_of_the_key()
    {
        byte[] number = new byte[96];
        number[0] = 0x80;
        number[^1] = 1;
        byte[] tooShort = [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field([3]), .. KeyWire.Field([0, .. number])];
        byte[] blob = new CertificateBuilder(Key, Authority)
        {
            Field = (name, value) => name == "authority key" ? tooShort : value,
        }.Blob();

        Assert.Equal(768, Assert.Throws<SshKeyException>(() => SshPublicKey.FromBlob(tooShort)).ShortRsaKeySize);
        SshKeyException refused = Assert.Throws<SshKeyException>(() => SshCertificate.FromBlob(blob));
        Assert.Null(refused.ShortRsaKeySize);
        Assert.Equal(SshKeyError.TooSmall, refused.Reason);
    }

    [Fact]
    public void What_is_no_certificate_or_not_signed_by_its_authority_is_refused()
    {
        SshPublicKey p256 = SshPublicKey.Parse(OpenSshKey.P256.Line);
        byte[] shortPoint = [.. KeyWire.Text("nistp256"), .. KeyWire.Field([4, .. new byte[63]])];
        byte[] noSignature = KeyWire.Field(new byte[64]);
        (string Fault, byte[] Blob)[] rows =
        [
            ("nothing", []),
            ("a role of 0", With("role", SshPrivateKeyTests.Number(0))),
            ("a role of 3", With("role", SshPrivateKeyTests.Number(3))),
            ("a role of 2^31 + 1", With("role", SshPrivateKeyTests.Number(0x8000_0001))),
            ("a key that is too short", With("key", KeyWire.Field(new byte[31]))),
            ("a point that is too short", new CertificateBuilder(p256, Authority) { Field = Put("key", shortPoint) }.Blob()),
            ("the type of another key", With("certificate type", Bytes("ecdsa-sha2-nistp256-cert-v01@openssh.com"))),
            ("a NUL in the key id", With("key id", Bytes("test\0"))),
            ("a NUL in a principal", With("principals", KeyWire.Text("user\0root"))),
            ("a principal cut short", With("principals", [.. KeyWire.Text("user"), 0, 0, 0, 5, 0x61])),
            ("a length cut short", With("principals", [0, 0])),
            ("an option without its data", With("critical options", KeyWire.Text("force-command"))),
            ("an extension without its data", With("extensions", KeyWire.Text("permit-pty"))),
            ("no authority", With("authority key", [])),
            ("an authority that goes on", With("authority key", [.. Authority.PublicKey.Blob.Span, 0])),
            ("a certificate as the authority", With("authority key", OpenSshCertificate.Ed25519.Blob)),
            ("another type of certificate there", With("authority key", KeyWire.Text("ssh-rsa-cert-v01@openssh.com"))),
            ("another authority", With("authority key", PeerKeys.OtherEd25519Host.PublicKey.Blob.ToArray())),
            ("no signature", With("signature", [])),
            ("a signature of zeros", With("signature", [.. KeyWire.Text("ssh-ed25519"), .. noSignature])),
            ("one of a type nobody knows here", With("signature", [.. KeyWire.Text("ssh-mldsa44-ed25519"), .. noSignature])),
            ("one of an RSA key", With("signature", [.. KeyWire.Text("rsa-sha2-512"), .. noSignature])),
            ("one with SHA-1", With("signature", [.. KeyWire.Text("ssh-rsa"), .. noSignature])),
            ("one of a browser", With("signature", [.. KeyWire.Text(Webauthn), .. noSignature])),
            ("one without a meaning", With("signature", [.. KeyWire.Text("x"), .. noSignature])),
            ("the right one that goes on", Changed("signature", signature => [.. signature, 0])),
            (
                "the right one under another name",
                Changed("signature", signature => [.. KeyWire.Text("x"), .. signature.AsSpan(KeyWire.Text("ssh-ed25519").Length)])
            ),
            ("one of a browser over an ECDSA key", BySignature(PeerKeys.EcdsaP256Host, Webauthn)),
            ("one of a browser over the other security key", BySignature(Authorities[6].Key, Webauthn)),
            ("a signature of zeros of an RSA key", BySignature(PeerKeys.RsaHost, "rsa-sha2-256")),
            ("something behind it", new CertificateBuilder(Key, Authority) { Behind = [0] }.Blob()),
        ];

        List<string> wrong = [];
        foreach ((string fault, byte[] blob) in rows)
        {
            (SshCertificate? certificate, SshKeyException? error) = Read(blob);
            if (error is not { Reason: SshKeyError.Malformed })
            {
                wrong.Add($"{fault}: {error?.ToString() ?? $"it was read, verified: {certificate?.IsSignatureVerified}"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(new CertificateBuilder(Key, Authority).Certificate().IsSignatureVerified);
    }

    [Fact]
    public void A_type_that_is_none_of_a_certificate_is_unsupported_and_named_escaped()
    {
        (string Type, string Says)[] rows =
        [
            ("ssh-dss-cert-v01@openssh.com", "ssh-dss-cert-v01@openssh.com"),
            ("ssh-ed25519-cert-v00@openssh.com", "ssh-ed25519-cert-v00@openssh.com"),
            ("SSH-ED25519-CERT-V01@OPENSSH.COM", "SSH-ED25519-CERT-V01@OPENSSH.COM"),
            ("rsa-sha2-512-cert-v01@openssh.com", "rsa-sha2-512-cert-v01@openssh.com"),
            ("ssh-ed25519", "ssh-ed25519"),
            ("", ""),
            ("\u001B]0;x\u0007", @"\u001B]0;x\u0007"),
        ];
        foreach ((string type, string says) in rows)
        {
            SshKeyException error = Refusal(With("certificate type", Bytes(type)));
            Assert.Equal((says, SshKeyError.Unsupported), (says, error.Reason));
            Assert.Contains(says, error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("\u001B", error.Message, StringComparison.Ordinal);
        }

        // The blob of a plain key is the likeliest thing to come in place of a certificate.
        Assert.Equal(SshKeyError.Unsupported, Refusal(OpenSshKey.Rsa.Blob).Reason);
        Assert.InRange(Refusal(With("certificate type", new byte[100_000])).Message.Length, 1, 500);
    }

    [Fact]
    public void A_certificate_cut_anywhere_is_malformed()
    {
        byte[] blob = OpenSshCertificate.Rsa.Blob;
        for (int length = 0; length < blob.Length; length++)
        {
            (_, SshKeyException? error) = Read(blob[..length]);
            if (error is not { Reason: SshKeyError.Malformed })
            {
                Assert.Fail($"The certificate cut to {length} of {blob.Length} bytes: {error?.ToString() ?? "it was read"}");
            }
        }
    }

    // An authority whose type a changed bit makes unknown is the only way to be read at all, and then nobody vouches for it.
    [Fact]
    public void No_certificate_with_a_changed_bit_is_a_verified_one()
    {
        byte[] blob = new CertificateBuilder(Key, PeerKeys.EcdsaP256Host)
        {
            CriticalOptions = [("force-command", KeyWire.Text("true"))],
            Extensions = [("permit-pty", [])],
        }.Blob();
        Assert.True(SshCertificate.FromBlob(blob).IsSignatureVerified);

        List<string> wrong = [];
        for (int i = 0; i < blob.Length; i++)
        {
            byte[] changed = [.. blob];
            changed[i] ^= 1;
            (SshCertificate? certificate, _) = Read(changed);
            if (
                certificate
                is not (null or { IsSignatureVerified: false, AuthorityAlgorithm: null, Authority.IsSupported: false })
            )
            {
                wrong.Add($"byte {i} of {blob.Length}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // All of these OpenSSH takes too.
    [Fact]
    public void What_the_format_leaves_open_is_accepted()
    {
        (string Name, byte[] Blob)[] rows =
        [
            ("options out of order", WithOptions(("source-address", KeyWire.Text("::/0")), ("force-command", KeyWire.Text("x")))),
            ("an option twice", WithOptions(("force-command", KeyWire.Text("x")), ("force-command", KeyWire.Text("y")))),
            ("an option of no meaning", WithOptions(("", []))),
            ("the reserved field in use", With("reserved", [1, 2, 3])),
            ("an empty nonce", With("nonce", [])),
            ("an empty principal", With("principals", KeyWire.Text(""))),
        ];
        foreach ((string name, byte[] blob) in rows)
        {
            (SshCertificate? certificate, SshKeyException? error) = Read(blob);
            Assert.True(certificate is { IsSignatureVerified: true }, $"{name}: {error}");
        }

        SshCertificate options = SshCertificate.FromBlob(rows[0].Blob);
        Assert.Equal(["source-address", "force-command"], options.CriticalOptions);
        Assert.Equal(["force-command", "force-command"], SshCertificate.FromBlob(rows[1].Blob).CriticalOptions);
        Assert.Empty(
            new CertificateBuilder(Key, Authority) { Principals = [] }
                .Certificate()
                .Principals
        );
        Assert.Equal([""], SshCertificate.FromBlob(rows[5].Blob).Principals);
    }

    [Fact]
    public void As_many_entries_as_the_limit_are_within_it_and_one_more_is_not()
    {
        string[] three = ["a", "b", "c"];
        (string Name, byte[] Data)[] options = [.. three.Select(name => (name, Array.Empty<byte>()))];
        byte[] blob = new CertificateBuilder(Key, Authority)
        {
            Principals = three,
            CriticalOptions = options,
            Extensions = options,
        }.Blob();
        Assert.Equal(three, SshCertificate.FromBlob(blob, new RemoteLimits { MaxCertificateEntries = 3 }).Principals);

        var two = new RemoteLimits { MaxCertificateEntries = 2 };
        (string Kind, byte[] Blob)[] rows =
        [
            ("principals", new CertificateBuilder(Key, Authority) { Principals = three }.Blob()),
            ("critical options", new CertificateBuilder(Key, Authority) { CriticalOptions = options }.Blob()),
            ("extensions", new CertificateBuilder(Key, Authority) { Extensions = options }.Blob()),
        ];
        foreach ((string kind, byte[] tooMany) in rows)
        {
            SshKeyException error = Assert.Throws<SshKeyException>(() => SshCertificate.FromBlob(tooMany, two));
            Assert.Equal((kind, SshKeyError.TooLarge), (kind, error.Reason));
            Assert.Contains(nameof(RemoteLimits.MaxCertificateEntries), error.Message, StringComparison.Ordinal);
            Assert.Contains(kind, error.Message, StringComparison.Ordinal);
        }
    }

    // A list of revoked keys reads certificates in this way, and what it holds may come from anybody.
    [Fact]
    public void Reading_one_unverified_keeps_to_the_limit_of_entries_too()
    {
        string[] three = ["a", "b", "c"];
        (string Name, byte[] Data)[] options = [.. three.Select(name => (name, Array.Empty<byte>()))];
        (string Kind, CertificateBuilder Builder)[] rows =
        [
            ("principals", new(Key, Authority) { Principals = three }),
            ("critical options", new(Key, Authority) { CriticalOptions = options }),
            ("extensions", new(Key, Authority) { Extensions = options }),
        ];
        foreach ((string kind, CertificateBuilder builder) in rows)
        {
            byte[] blob = builder.Blob();
            SshKeyException error = Assert.Throws<SshKeyException>(() =>
                SshCertificate.ReadUnverified(blob, new RemoteLimits { MaxCertificateEntries = 2 })
            );
            Assert.Equal((kind, SshKeyError.TooLarge), (kind, error.Reason));
            Assert.Contains(kind, error.Message, StringComparison.Ordinal);
            _ = SshCertificate.ReadUnverified(blob, new RemoteLimits { MaxCertificateEntries = 3 });
        }
    }

    // To a program written in C the name ends there, so it would know an option that this module does not.
    [Fact]
    public void A_NUL_in_the_name_of_an_option_is_malformed()
    {
        (string Name, byte[] Data)[] options = [("force-command\0x", KeyWire.Text("true"))];
        CertificateBuilder[] builders =
        [
            new(Key, Authority) { CriticalOptions = options },
            new(Key, Authority) { Extensions = options },
        ];
        foreach (CertificateBuilder builder in builders)
        {
            byte[] blob = builder.Blob();
            Assert.Equal(SshKeyError.Malformed, Refusal(blob).Reason);
            SshKeyException unverified = Assert.Throws<SshKeyException>(() =>
                SshCertificate.ReadUnverified(blob, RemoteLimits.Default)
            );
            Assert.Equal(SshKeyError.Malformed, unverified.Reason);
        }
    }

    // These three alone: else a forger would only have to name an algorithm that nobody here can check.
    [Fact]
    public void A_signature_that_cannot_be_checked_here_leaves_the_certificate_unverified()
    {
        (string Name, byte[] Blob)[] rows =
        [
            ("an authority of a newer type", With("authority key", KeyWire.Text("ssh-mldsa44-ed25519"))),
            ("an RSA one that signed with SHA-1", BySignature(PeerKeys.RsaHost, "ssh-rsa")),
            ("a security key that signed through a browser", BySignature(Authorities[7].Key, Webauthn)),
        ];
        foreach ((string name, byte[] blob) in rows)
        {
            SshCertificate certificate = SshCertificate.FromBlob(blob);
            Assert.False(certificate.IsSignatureVerified, name);
            Assert.Null(certificate.AuthorityAlgorithm);
            Assert.Equal((name, Key), (name, certificate.Key));
            Assert.Equal(["user"], certificate.Principals);
            Assert.Equal(blob, certificate.Blob.ToArray());
        }

        Assert.Equal(SkEcdsa, SshCertificate.FromBlob(rows[2].Blob).Authority.KeyType);
    }

    [Fact]
    public void Times_are_seconds_since_1970_and_two_values_are_no_bound()
    {
        const ulong LastSecond = 253_402_300_799;
        (ulong Seconds, DateTimeOffset? After, DateTimeOffset? Before)[] rows =
        [
            (0, null, DateTimeOffset.UnixEpoch),
            (1, DateTimeOffset.UnixEpoch.AddSeconds(1), DateTimeOffset.UnixEpoch.AddSeconds(1)),
            (1_767_225_600, Utc(2026), Utc(2026)),
            (LastSecond, Utc(9999, 12, 31, 23, 59, 59), Utc(9999, 12, 31, 23, 59, 59)),
            (LastSecond + 1, DateTimeOffset.MaxValue, DateTimeOffset.MaxValue),
            (long.MaxValue, DateTimeOffset.MaxValue, DateTimeOffset.MaxValue),
            (ulong.MaxValue - 1, DateTimeOffset.MaxValue, DateTimeOffset.MaxValue),
            (ulong.MaxValue, DateTimeOffset.MaxValue, null),
        ];
        foreach ((ulong seconds, DateTimeOffset? after, DateTimeOffset? before) in rows)
        {
            SshCertificate certificate = new CertificateBuilder(Key, Authority)
            {
                ValidAfter = seconds,
                ValidBefore = seconds,
            }.Certificate();
            Assert.Equal((seconds, after, before), (seconds, certificate.ValidAfter, certificate.ValidBefore));
        }
    }

    [Fact]
    public void The_texts_come_as_they_stand_with_bad_UTF8_replaced()
    {
        byte[] text = [0x1B, .. "[31m\r\n caf\u00E9"u8, 0xFF];
        const string Expected = "\u001B[31m\r\n caf\u00E9\uFFFD";

        Assert.Equal(Expected, SshCertificate.FromBlob(With("key id", text)).KeyId);
        Assert.Equal([Expected], SshCertificate.FromBlob(With("principals", KeyWire.Field(text))).Principals);
        byte[] options = [.. KeyWire.Field(text), .. KeyWire.Field([])];
        Assert.Equal([Expected], SshCertificate.FromBlob(With("critical options", options)).CriticalOptions);
    }

    [Fact]
    public void The_blob_is_copied()
    {
        byte[] blob = OpenSshCertificate.Ed25519.Blob;
        SshCertificate certificate = SshCertificate.FromBlob(blob);
        Array.Clear(blob);
        Assert.Equal(OpenSshCertificate.Ed25519.Blob, certificate.Blob.ToArray());
    }

    // For a list of revoked keys, which counts whoever has signed what it names.
    [Fact]
    public void A_certificate_that_is_read_unverified_says_so_whatever_its_signature_is()
    {
        SshCertificate signed = SshCertificate.ReadUnverified(OpenSshCertificate.Ed25519.Blob, RemoteLimits.Default);
        Assert.False(signed.IsSignatureVerified);
        Assert.Null(signed.AuthorityAlgorithm);
        Assert.Equal("alice@example.org", signed.KeyId);

        SshCertificate unsigned = SshCertificate.ReadUnverified(With("signature", []), RemoteLimits.Default);
        Assert.False(unsigned.IsSignatureVerified);
        Assert.Equal(Key, unsigned.Key);

        byte[] roleOfNobody = With("role", SshPrivateKeyTests.Number(0));
        SshKeyException error = Assert.Throws<SshKeyException>(() =>
            SshCertificate.ReadUnverified(roleOfNobody, RemoteLimits.Default)
        );
        Assert.Equal(SshKeyError.Malformed, error.Reason);
    }

    [Fact]
    public void A_line_is_read_wherever_it_stands_in_its_file()
    {
        string line = OpenSshCertificate.Ed25519.Line;
        string[] words = line.Split(' ');
        string[] texts =
        [
            line,
            line + "\n",
            line + "\r\n",
            $"{words[0]} {words[1]}",
            $"\t {words[0]} \t {words[1]}\ta comment of \"any\" kind",
            $"# a comment\n\n  \t\r\n#\n{line}\n",
            $"{line}\n{OpenSshCertificate.P256.Line}\nnothing of a certificate",
        ];
        foreach (string text in texts)
        {
            Assert.Equal(OpenSshCertificate.Ed25519.Blob, SshCertificate.Parse(text).Blob.ToArray());
        }
    }

    [Fact]
    public void A_text_without_a_certificate_in_its_first_line_is_refused()
    {
        string line = OpenSshCertificate.Ed25519.Line;
        string[] words = line.Split(' ');
        string[] other = OpenSshCertificate.P256.Line.Split(' ');
        string damaged = Convert.ToBase64String(With("role", SshPrivateKeyTests.Number(3)));
        (string Name, string Text, SshKeyError Reason)[] rows =
        [
            ("nothing", "", SshKeyError.Malformed),
            ("comments", "# one\n# two\n", SshKeyError.Malformed),
            ("a type alone", words[0], SshKeyError.Malformed),
            ("a type and white space", words[0] + " \t \n", SshKeyError.Malformed),
            ("the blob alone", words[1], SshKeyError.Malformed),
            ("no base64", $"{words[0]} {words[1][..^3]}!==", SshKeyError.Malformed),
            ("base64 of a length that is none", $"{words[0]} {words[1]}A", SshKeyError.Malformed),
            ("the type of another certificate", $"{words[0]} {other[1]}", SshKeyError.Malformed),
            ("the type of the plain key", $"ssh-ed25519 {words[1]}", SshKeyError.Malformed),
            ("a type in capitals", $"{words[0].ToUpperInvariant()} {words[1]}", SshKeyError.Malformed),
            ("two lines of a Mac of old", $"{words[0]} {words[1]}\r{line}", SshKeyError.Malformed),
            ("an option in front of the type", "cert-authority " + line, SshKeyError.Malformed),
            ("a damaged blob", $"{words[0]} {damaged}", SshKeyError.Malformed),
            ("another line first", $"nothing of a certificate\n{line}", SshKeyError.Malformed),
            ("a plain key", OpenSshKey.Ed25519.Line, SshKeyError.Unsupported),
        ];

        List<string> wrong = [];
        foreach ((string name, string text, SshKeyError reason) in rows)
        {
            Exception? thrown = Record.Exception(() => SshCertificate.Parse(text));
            if (thrown is not SshKeyException error || error.Reason != reason)
            {
                wrong.Add($"{name}: {thrown?.ToString() ?? "it was read"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => SshCertificate.Parse(null!)).ParamName);
    }

    [Fact]
    public void A_text_may_be_as_long_as_a_key_file()
    {
        string line = OpenSshCertificate.Rsa.Line;
        SshCertificate certificate = SshCertificate.Parse(line, new RemoteLimits { MaxKeyFileLength = line.Length });
        Assert.Equal(OpenSshCertificate.Rsa.Blob, certificate.Blob.ToArray());

        var less = new RemoteLimits { MaxKeyFileLength = line.Length - 1 };
        SshKeyException error = Assert.Throws<SshKeyException>(() => SshCertificate.Parse(line, less));
        Assert.Equal(SshKeyError.TooLarge, error.Reason);
        Assert.Contains(nameof(RemoteLimits.MaxKeyFileLength), error.Message, StringComparison.Ordinal);
    }

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static DateTimeOffset Utc(int year, int month = 1, int day = 1, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    // Writes `content` in place of one field.
    private static Func<string, byte[], byte[]> Put(string field, byte[] content) =>
        (name, value) => name == field ? content : value;

    private static byte[] With(string field, byte[] content) =>
        new CertificateBuilder(Key, Authority) { Field = Put(field, content) }.Blob();

    private static byte[] Changed(string field, Func<byte[], byte[]> change) =>
        new CertificateBuilder(Key, Authority) { Field = (name, value) => name == field ? change(value) : value }.Blob();

    private static byte[] WithOptions(params (string Name, byte[] Data)[] options) =>
        new CertificateBuilder(Key, Authority) { CriticalOptions = options }.Blob();

    // A certificate of this authority with a signature that says it was made in this way and holds nothing.
    private static byte[] BySignature(SshPrivateKey authority, string name) =>
        new CertificateBuilder(Key, authority)
        {
            Field = Put("signature", [.. KeyWire.Text(name), .. KeyWire.Field(new byte[256])]),
        }.Blob();

    // Any other exception than the one that a certificate is refused with fails the test.
    private static (SshCertificate? Certificate, SshKeyException? Error) Read(byte[] blob)
    {
        try
        {
            return (SshCertificate.FromBlob(blob), null);
        }
        catch (SshKeyException e)
        {
            return (null, e);
        }
    }

    private static SshKeyException Refusal(byte[] blob) => Assert.Throws<SshKeyException>(() => SshCertificate.FromBlob(blob));
}

// Certificates that ssh-keygen 10.6p2 signed over the keys of OpenSshKey, one for each type, and what its -L prints of them. The
// authorities were made for this and are gone.
internal sealed record OpenSshCertificate(
    string Line,
    OpenSshKey Key,
    string Authority,
    SshSignatureAlgorithm AuthorityAlgorithm,
    string KeyId
)
{
    private const string Ed25519Authority = "SHA256:fI+UP4aS2GWtZhz59iAOUb2hrgwEs6LV1rWkcvNyZEw";
    private const string P384Authority = "SHA256:Jtkvigb/oHLJIIA0mWFyIdh9hJK/O5cXJunfjBSeUag";
    private const string RsaAuthority = "SHA256:P2h8UKUI+5Os2rSvCf6bNPJryoagtuzC9w+ZGXHJkhk";

    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public SshCertificateRole Role { get; init; } = SshCertificateRole.User;

    public ulong Serial { get; init; }

    public string[] Principals { get; init; } = ["u"];

    public string[] CriticalOptions { get; init; } = [];

    public DateTimeOffset? ValidAfter { get; init; }

    public DateTimeOffset? ValidBefore { get; init; }

    public static OpenSshCertificate Ed25519 { get; } =
        new(
            "ssh-ed25519-cert-v01@openssh.com AAAAIHNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tAAAAIP8AznzUGH05MOH"
                + "pVrPtdrqPo0fEobsUlTT7dB7FiTuYAAAAIG68KhVTJQsjTbxzE6pXYudokwwhLuYY3+6m22r4du5KAAAAAAAAAAcAAAABAAAAEWFsaWNlQGV"
                + "4YW1wbGUub3JnAAAAEQAAAAVhbGljZQAAAARyb290AAAAAGlVuQAAAAAAazbsgAAAAEYAAAANZm9yY2UtY29tbWFuZAAAAA0AAAAJL2Jpbi9"
                + "0cnVlAAAADnNvdXJjZS1hZGRyZXNzAAAADgAAAAoxMC4wLjAuMC84AAAAggAAABVwZXJtaXQtWDExLWZvcndhcmRpbmcAAAAAAAAAF3Blcm1"
                + "pdC1hZ2VudC1mb3J3YXJkaW5nAAAAAAAAABZwZXJtaXQtcG9ydC1mb3J3YXJkaW5nAAAAAAAAAApwZXJtaXQtcHR5AAAAAAAAAA5wZXJtaXQ"
                + "tdXNlci1yYwAAAAAAAAAAAAAAMwAAAAtzc2gtZWQyNTUxOQAAACA4q+N8w32N/sLV8aP96Yc9AUjuH8Da4Fbq6qQtNhBK1gAAAFMAAAALc3N"
                + "oLWVkMjU1MTkAAABA0AUDAVMUkwzkWkKPQ9wdpy+SmzlDgfqTWYjGMWj0aoswfyGTtIlMCCBR6kl33XeXRRRTCtoxZetIFquaQdfKAw== ed"
                + "25519 of a test",
            OpenSshKey.Ed25519,
            Ed25519Authority,
            SshSignatureAlgorithm.Ed25519,
            "alice@example.org"
        )
        {
            Serial = 7,
            Principals = ["alice", "root"],
            CriticalOptions = ["force-command", "source-address"],
            ValidAfter = Start,
            ValidBefore = End,
        };

    public static OpenSshCertificate P256 { get; } =
        new(
            "ecdsa-sha2-nistp256-cert-v01@openssh.com AAAAKGVjZHNhLXNoYTItbmlzdHAyNTYtY2VydC12MDFAb3BlbnNzaC5jb20"
                + "AAAAg0gWmbr08ked304/4PTkMgJc6BY9m3zvP1O9RvJalk3oAAAAIbmlzdHAyNTYAAABBBABunMLj2pjS5Z+2YyQYgc/dPlsdjbcD2aQajFT"
                + "GtQ1rydwJHvSMqUVybDEYTUJx3a//+r8g+wz2QxzCCXfi0+MAAAAAAAAAAAAAAAIAAAAEd2ViMQAAACUAAAAQd2ViMS5leGFtcGxlLm9yZwA"
                + "AAA0qLmV4YW1wbGUubmV0AAAAAAAAAAD//////////wAAAAAAAAAAAAAAAAAAAIgAAAATZWNkc2Etc2hhMi1uaXN0cDM4NAAAAAhuaXN0cDM"
                + "4NAAAAGEEXRn7zVeoLzIC6HMhmLN4DSjDHEir1knGEaj96AW4hOGZ2abmNca6jEDrw37SriYcnX9WP4Glm9Xpc9e9+iumzCjif5CEYgweimv"
                + "UCARLz64yBAf1d3xqVDPfBplzUnkAAAAAhAAAABNlY2RzYS1zaGEyLW5pc3RwMzg0AAAAaQAAADA6DqTBYlAeeH1u8zTbHf5qiF2kivT7Th/"
                + "60gMpRRmr+B9CwBVxcZYtCQSPXiTSbVwAAAAxAOuUAiX10wtRRuw7+0NPn1Yi3PGNPvWKS54KwTBwZHH7UYu0V0GsW9YUCSO5pnIEsw== p2"
                + "56 of a test",
            OpenSshKey.P256,
            P384Authority,
            SshSignatureAlgorithm.EcdsaNistP384,
            "web1"
        )
        {
            Role = SshCertificateRole.Host,
            Principals = ["web1.example.org", "*.example.net"],
        };

    public static OpenSshCertificate P384 { get; } =
        new(
            "ecdsa-sha2-nistp384-cert-v01@openssh.com AAAAKGVjZHNhLXNoYTItbmlzdHAzODQtY2VydC12MDFAb3BlbnNzaC5jb20"
                + "AAAAg94yWknb97dDfSdfq9S2cv7Huhu537No8lhSRfKuO6HQAAAAIbmlzdHAzODQAAABhBJIQxaorZhI8pU/yj3V6koYGcLw6L3h4hNfWjcr"
                + "6YTrbhI8D+fHRZGDRGZnIE1EK/VsHAoxNjce4ZN4U6HUEippNh0ost3t5hS6+CEFMTelj0FoqZoNCDlvT0SIBtiiyrAAAAAAAAAAAAAAAAQA"
                + "AAA1ubyBwcmluY2lwYWxzAAAAAAAAAAAAAAAAAAAAAGs27IAAAAAAAAAAggAAABVwZXJtaXQtWDExLWZvcndhcmRpbmcAAAAAAAAAF3Blcm1"
                + "pdC1hZ2VudC1mb3J3YXJkaW5nAAAAAAAAABZwZXJtaXQtcG9ydC1mb3J3YXJkaW5nAAAAAAAAAApwZXJtaXQtcHR5AAAAAAAAAA5wZXJtaXQ"
                + "tdXNlci1yYwAAAAAAAAAAAAAAMwAAAAtzc2gtZWQyNTUxOQAAACA4q+N8w32N/sLV8aP96Yc9AUjuH8Da4Fbq6qQtNhBK1gAAAFMAAAALc3N"
                + "oLWVkMjU1MTkAAABAeKVanFMhJEMMFmCymOl2gvcfeEsMcpD3zZKCqOF3oiPo9D+rxNMm76xOlsDKZJxg6mfWYdT6AS8Ein+BtNZYCw== p3"
                + "84 of a test",
            OpenSshKey.P384,
            Ed25519Authority,
            SshSignatureAlgorithm.Ed25519,
            "no principals"
        )
        {
            Principals = [],
            ValidBefore = End,
        };

    public static OpenSshCertificate P521 { get; } =
        new(
            "ecdsa-sha2-nistp521-cert-v01@openssh.com AAAAKGVjZHNhLXNoYTItbmlzdHA1MjEtY2VydC12MDFAb3BlbnNzaC5jb20"
                + "AAAAgLB6HDaid4HdiFKXTZCPPQoqALW4ldnB1ca6D28thiE0AAAAIbmlzdHA1MjEAAACFBAHYwQ3A3IcuLVs5KkNe8rvWSWXbvTakL2srZoe"
                + "DWTx0GLNw4Z8KiyzXbM7pt2zt9mGc2f67N2s/9NZqKDpg2BSUhwHt7DvwO5quK04FsJEaXI5un3mqKjHj/w4JNhIR1J2YkNzWNuYU6UQNIV3"
                + "QAhxUU5fl+xHrLXVxlbFz+9g4LhL5WAAAAAAAAAAAAAAAAQAAAAVhZnRlcgAAAAUAAAABdQAAAABpVbkA//////////8AAAAAAAAAggAAABV"
                + "wZXJtaXQtWDExLWZvcndhcmRpbmcAAAAAAAAAF3Blcm1pdC1hZ2VudC1mb3J3YXJkaW5nAAAAAAAAABZwZXJtaXQtcG9ydC1mb3J3YXJkaW5"
                + "nAAAAAAAAAApwZXJtaXQtcHR5AAAAAAAAAA5wZXJtaXQtdXNlci1yYwAAAAAAAAAAAAABFwAAAAdzc2gtcnNhAAAAAwEAAQAAAQEAuqH+7cz"
                + "O/FAqeqURtnwFv70GV3bFWxCBa1CZ1BI9NEXDRwtIubZSGKetc6hsoVmX9ueMLpFnMOxNIUQRwW/o81QHHaVJyKk9XcfC6UIqkL9h5oBtnG2"
                + "PLWZuoApO9Gijo2KLIfe1ifohll9R5LsAM7vKO7M0O8XdDnjEQGgLSr2IvSY4mSWOqNrgHSVTegjWqQjDjZVH89DI1M6WKWTAkfmD2Hyl07l"
                + "Ko950iZ3cDDUsBC06BB6ZXojC+PzYHOukgp/IsyiN+twjvwjlXhwWAtTYUQ7hsfWzaA+GFEPOVFZum1DHFSJBISO+E/TxNWENYLiJ0zoCE1I"
                + "lPixy50u0SwAAARQAAAAMcnNhLXNoYTItNTEyAAABAKtGuIpzcdU+evAtLNtoHYFDKeEXbkmfo8+v0yWQpHfBjrV3HY29DhEDscRl0eDOcAn"
                + "7881akPxxtlUhpkEWo+DVUnXY6eVAQiXmO3cnQ9FbHzY6gCptkAQlIsE4hZoNQ0RuqT4VQqYt0SlscuR0GJDzY1mf9lUfsUg5KF0cYBGTWjd"
                + "6fUOvUY4byzK60noL4cMkohsIWF1yCIA+nyWCh+mvn3LaJwLCf4rrFG/GlbwvLdgTTXNGGeapxvfMfNy5EuJYLlwNihszsQbtRzmrhH/X/nJ"
                + "ojvQXHrltRLY/rMsgF7HwxgHpOmiHR5uSI8Heu676mllQPZjhIyR2EfYU0lc= p521 of a test",
            OpenSshKey.P521,
            RsaAuthority,
            SshSignatureAlgorithm.RsaSha512,
            "after"
        )
        {
            ValidAfter = Start,
        };

    public static OpenSshCertificate Rsa { get; } =
        new(
            "ssh-rsa-cert-v01@openssh.com AAAAHHNzaC1yc2EtY2VydC12MDFAb3BlbnNzaC5jb20AAAAgUf7mpC9Ufl0+D9tiIMbGIjm"
                + "P+3GXe9Wobgut6FhhvfIAAAADAQABAAABAQC3f5CCBUbEBCQIThAHCeGqwfN8YNanuKCbBFGViuNfl8hPoXciV8in77is+SjOW3JY0jI71HR"
                + "Ddv6LfW98VBdg6vjAfkWKAFCDDi727EFbP6gyULhsXcJzOyx9cd4S9GDJU7OWlQQ6ByAUrqYhmJamKsCNzvlhc/0pYAWRo9g6yc6YsGhsvuG"
                + "Wu60YU+6qjdUYQTEN4t1rPSEwsYOV4HU+MtKwvM+Mx5Q41x/EFNkNQl87BmvMtbktL4CDcymoAIajD0dndqnRkJFZRWxd19toZe1q5L6uJJ9"
                + "vRBS10XRWNPmfZuPDS7ngGKwXy9lxB4JP61i52y57YGmLO376jTCX//////////8AAAABAAAAAAAAAAUAAAABdQAAAAAAAAAA//////////8"
                + "AAAAAAAAAAAAAAAAAAAEXAAAAB3NzaC1yc2EAAAADAQABAAABAQC6of7tzM78UCp6pRG2fAW/vQZXdsVbEIFrUJnUEj00RcNHC0i5tlIYp61"
                + "zqGyhWZf254wukWcw7E0hRBHBb+jzVAcdpUnIqT1dx8LpQiqQv2HmgG2cbY8tZm6gCk70aKOjYosh97WJ+iGWX1HkuwAzu8o7szQ7xd0OeMR"
                + "AaAtKvYi9JjiZJY6o2uAdJVN6CNapCMONlUfz0MjUzpYpZMCR+YPYfKXTuUqj3nSJndwMNSwELToEHpleiML4/Ngc66SCn8izKI363CO/COV"
                + "eHBYC1NhRDuGx9bNoD4YUQ85UVm6bUMcVIkEhI74T9PE1YQ1guInTOgITUiU+LHLnS7RLAAABFAAAAAxyc2Etc2hhMi0yNTYAAAEAtUOdKuo"
                + "6IlsubFnfm+QUOpPpls3nEXG2aOKxZkM9ZfGwwYgSLdS6NMYUjmmWsG8sniSbpeA2oz+maZ0ONwEY8zVP5lAmR3qerkPYlw4XPMtrvUdVwaJ"
                + "lcUA+vYJR2ALGAR1tpf5tTXAUM4R7Nd5VLEH1XPyLywPFpzE5WSBslTwheY+4NeejL8Hfgtb39I3jb2jYkk1A1rIFDI8t2D4A2DikYGyjMqr"
                + "Ctn5XQqP4FmxINDbhMTVa5yWmfAaW8rd58B7zfGl3MYc0NHkly0UNTqQymAsNxNYsH9U4bXf4Sp5xRJiOrQWfkuNZOs02yNFrNIs6YEoQppk"
                + "lG6nkuKqX4w== rsa of a test",
            OpenSshKey.Rsa,
            RsaAuthority,
            SshSignatureAlgorithm.RsaSha256,
            ""
        )
        {
            Serial = ulong.MaxValue,
        };

    public static OpenSshCertificate SecurityKeyEd25519 { get; } =
        new(
            "sk-ssh-ed25519-cert-v01@openssh.com AAAAI3NrLXNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tAAAAIKcxkuRK"
                + "3wC7e6bw/z9tbkLNHzgTEEo6bNwUMDMwmIItAAAAIFg6dePlje0q2nz2YPFU72fMPB/wPPSM27fZzlg4yJlqAAAABHNzaDoAAAAAAAAAAAAA"
                + "AAEAAAAFdG91Y2gAAAAFAAAAAXUAAAAAAAAAAP//////////AAAAFwAAAA92ZXJpZnktcmVxdWlyZWQAAAAAAAAAggAAABVwZXJtaXQtWDEx"
                + "LWZvcndhcmRpbmcAAAAAAAAAF3Blcm1pdC1hZ2VudC1mb3J3YXJkaW5nAAAAAAAAABZwZXJtaXQtcG9ydC1mb3J3YXJkaW5nAAAAAAAAAApw"
                + "ZXJtaXQtcHR5AAAAAAAAAA5wZXJtaXQtdXNlci1yYwAAAAAAAAAAAAAAMwAAAAtzc2gtZWQyNTUxOQAAACA4q+N8w32N/sLV8aP96Yc9AUju"
                + "H8Da4Fbq6qQtNhBK1gAAAFMAAAALc3NoLWVkMjU1MTkAAABA4wPsC4rDOmiwZug2v+FcRw9A0kRTtKRQuTUzUWPtdcrFaX0SV3KX/PkzKlWY"
                + "5vxKvv4mGl+q9aJ+XJimt3maAw== sk-ed25519 of a test",
            OpenSshKey.SecurityKeyEd25519,
            Ed25519Authority,
            SshSignatureAlgorithm.Ed25519,
            "touch"
        )
        {
            CriticalOptions = ["verify-required"],
        };

    public static OpenSshCertificate SecurityKeyP256 { get; } =
        new(
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com AAAAK3NrLWVjZHNhLXNoYTItbmlzdHAyNTYtY2VydC12MDFAb3BlbnNz"
                + "aC5jb20AAAAgOIOrQkYYJPSRv3AKudNHpZY4CsIfmiNsmsSBIW5ZPpMAAAAIbmlzdHAyNTYAAABBBLDpw/N+Oz7mmCLyC3GzwkIc9+Yon8et"
                + "NUtnAVYOilCxZFMBp94tHa5AngkTPrdKnjw2krxULOBGirjDYBz2J20AAAAEc3NoOgAAAAAAAAAAAAAAAgAAAAZkZXZpY2UAAAAFAAAAAWgA"
                + "AAAAAAAAAP//////////AAAAAAAAAAAAAAAAAAAAiAAAABNlY2RzYS1zaGEyLW5pc3RwMzg0AAAACG5pc3RwMzg0AAAAYQRdGfvNV6gvMgLo"
                + "cyGYs3gNKMMcSKvWScYRqP3oBbiE4ZnZpuY1xrqMQOvDftKuJhydf1Y/gaWb1elz1736K6bMKOJ/kIRiDB6Ka9QIBEvPrjIEB/V3fGpUM98G"
                + "mXNSeQAAAACDAAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAABoAAAAMG3Pqr13SXtoWLDIXNuTo8aMNKXKgkoyyrw6mdcohkwB8YMmzbhL1qu5"
                + "HLRZ/qKHkAAAADAe9x/7EFIzvL0me7oH6JltpSX/mmdsvQOMRb2IawygNBKt0HKX4XDohJ88fUzMf5U= sk-p256 of a test",
            OpenSshKey.SecurityKeyP256,
            P384Authority,
            SshSignatureAlgorithm.EcdsaNistP384,
            "device"
        )
        {
            Role = SshCertificateRole.Host,
            Principals = ["h"],
        };

    public static OpenSshCertificate[] All => [Ed25519, P256, P384, P521, Rsa, SecurityKeyEd25519, SecurityKeyP256];

    // A new array each time.
    public byte[] Blob => Convert.FromBase64String(Line.Split(' ')[1]);
}
