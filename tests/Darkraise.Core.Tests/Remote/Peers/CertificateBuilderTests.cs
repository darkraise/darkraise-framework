using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Peers;

// The format is that of OpenSSH's PROTOCOL.certkeys.
public sealed class CertificateBuilderTests
{
    // In the order of the format, and whether each has its length in front.
    private static readonly (string Name, bool IsString)[] Fields =
    [
        ("certificate type", true),
        ("nonce", true),
        ("key", false),
        ("serial", false),
        ("role", false),
        ("key id", true),
        ("principals", true),
        ("valid after", false),
        ("valid before", false),
        ("critical options", true),
        ("extensions", true),
        ("reserved", true),
        ("authority key", true),
        ("signature", true),
    ];

    public static TheoryData<string> FieldNames => [.. Fields.Select(static row => row.Name)];

    // Written with Python's cryptography from the same keys and values. Ed25519 signs the same bytes the same way each time.
    [Fact]
    public void The_certificate_is_the_one_that_another_program_makes()
    {
        var builder = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, PeerKeys.OtherEd25519Host)
        {
            Serial = 7,
            KeyId = "a k\u00e9y id",
            Principals = ["user", "other"],
            ValidAfter = 1_000_000,
            ValidBefore = 1_000_003_600,
            CriticalOptions = [("force-command", [0, 0, 0, 9, .. "/bin/true"u8])],
            Extensions = [("permit-X11-forwarding", []), ("x@example.org", [1, 2])],
        };

        const string expected =
            "AAAAIHNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tAAAAIE5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OAAAAINyu"
            + "CluVpf39UCNnydp10l2pJ/I+iEUGLeVCm/7B9FvMAAAAAAAAAAcAAAABAAAACWEga8OpeSBpZAAAABEAAAAEdXNlcgAAAAVvdGhlcgAA"
            + "AAAAD0JAAAAAADua2BAAAAAiAAAADWZvcmNlLWNvbW1hbmQAAAANAAAACS9iaW4vdHJ1ZQAAADQAAAAVcGVybWl0LVgxMS1mb3J3YXJk"
            + "aW5nAAAAAAAAAA14QGV4YW1wbGUub3JnAAAAAgECAAAAAAAAADMAAAALc3NoLWVkMjU1MTkAAAAgM8yWU/gkiK3VIwxUIZR9kt2sntOO"
            + "wt1wbvoRIKvWhF4AAABTAAAAC3NzaC1lZDI1NTE5AAAAQBIIaVhC8GH6YM55Ct6iUH7Gr6IYPE/y622lmdPEQ68zWo62R2e7XHA32JP4"
            + "Q2Wr2zcWesQ/s41Dc3+J8AToqgo=";
        Assert.Equal(expected, Convert.ToBase64String(builder.Blob()));
        Assert.Equal($"ssh-ed25519-cert-v01@openssh.com {expected}", builder.Line());
        Assert.Equal($"ssh-ed25519-cert-v01@openssh.com {expected} of a test", builder.Line("of a test"));
    }

    [Fact]
    public void What_is_not_set_makes_a_certificate_for_the_user_that_holds_for_ever()
    {
        var builder = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, PeerKeys.OtherEd25519Host);

        SshCertificate certificate = builder.Certificate();

        Assert.Equal(PeerKeys.Ed25519User.PublicKey, certificate.Key);
        Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey, certificate.Authority);
        Assert.Equal(SshCertificateRole.User, certificate.Role);
        Assert.Equal(0ul, certificate.Serial);
        Assert.Equal("test", certificate.KeyId);
        Assert.Equal(["user"], certificate.Principals);
        Assert.Null(certificate.ValidAfter);
        Assert.Null(certificate.ValidBefore);
        Assert.Empty(certificate.CriticalOptions);
        Assert.True(certificate.IsVerified);
        Assert.Equal(builder.Blob(), certificate.Blob.ToArray());
    }

    // The type of a certificate over a security key has its "@openssh.com" once, at the end.
    [Fact]
    public void Every_type_of_key_has_its_type_of_certificate()
    {
        (SshPrivateKey Key, string Type)[] rows =
        [
            (PeerKeys.Ed25519Host, "ssh-ed25519-cert-v01@openssh.com"),
            (PeerKeys.EcdsaP256Host, "ecdsa-sha2-nistp256-cert-v01@openssh.com"),
            (PeerKeys.EcdsaP384Host, "ecdsa-sha2-nistp384-cert-v01@openssh.com"),
            (PeerKeys.EcdsaP521Host, "ecdsa-sha2-nistp521-cert-v01@openssh.com"),
            (PeerKeys.RsaHost, "ssh-rsa-cert-v01@openssh.com"),
            (SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519), "sk-ssh-ed25519-cert-v01@openssh.com"),
            (
                SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256),
                "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"
            ),
        ];
        foreach ((SshPrivateKey key, string type) in rows)
        {
            var builder = new CertificateBuilder(key.PublicKey, PeerKeys.OtherEd25519Host)
            {
                Role = 2,
                Serial = ulong.MaxValue,
                KeyId = type,
                Principals = [],
                ValidAfter = 1,
                ValidBefore = 2,
                CriticalOptions = [("an-option", [])],
            };

            SshCertificate certificate = builder.Certificate();

            Assert.StartsWith(type + " ", builder.Line(), StringComparison.Ordinal);
            Assert.Equal(type, TypeOf(certificate.Blob.Span));
            Assert.Equal(key.PublicKey, certificate.Key);
            Assert.Equal(SshCertificateRole.Host, certificate.Role);
            Assert.Equal(ulong.MaxValue, certificate.Serial);
            Assert.Equal(type, certificate.KeyId);
            Assert.Empty(certificate.Principals);
            Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(1), certificate.ValidAfter);
            Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(2), certificate.ValidBefore);
            Assert.Equal(["an-option"], certificate.CriticalOptions);
            Assert.True(certificate.IsVerified);
        }
    }

    [Fact]
    public void An_authority_signs_with_its_first_algorithm_or_the_one_that_is_set()
    {
        (SshPrivateKey Authority, SshSignatureAlgorithm? SignsWith, string Name)[] rows =
        [
            (PeerKeys.Ed25519Host, null, "ssh-ed25519"),
            (PeerKeys.EcdsaP384Host, null, "ecdsa-sha2-nistp384"),
            (PeerKeys.RsaHost, null, "rsa-sha2-512"),
            (PeerKeys.RsaHost, SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256"),
            (SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519), null, "sk-ssh-ed25519@openssh.com"),
            (
                SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256),
                null,
                "sk-ecdsa-sha2-nistp256@openssh.com"
            ),
        ];
        foreach ((SshPrivateKey authority, SshSignatureAlgorithm? signsWith, string name) in rows)
        {
            byte[] signature = [];
            var builder = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, authority)
            {
                SignsWith = signsWith,
                Field = (field, content) => field == "signature" ? signature = content : content,
            };

            SshCertificate certificate = builder.Certificate();

            Assert.Equal(name, TypeOf(signature));
            Assert.Equal(authority.PublicKey, certificate.Authority);
            Assert.True(certificate.IsVerified);
        }
    }

    [Fact]
    public void A_field_is_seen_once_by_its_name_with_what_it_holds()
    {
        var seen = new List<(string Name, byte[] Content)>();
        var builder = new CertificateBuilder(PeerKeys.EcdsaP256Host.PublicKey, PeerKeys.OtherEd25519Host)
        {
            Role = 2,
            Serial = 0x0102030405060708,
            Principals = ["a", "bc"],
            ValidAfter = 3,
            Extensions = [("x", [9])],
            Field = (name, content) =>
            {
                seen.Add((name, content));
                return content;
            },
        };

        byte[] blob = builder.Blob();

        Assert.Equal(Fields.Select(static field => field.Name), seen.Select(static field => field.Name));
        Assert.Equal(blob, Joined(seen));
        Assert.Equal("ecdsa-sha2-nistp256-cert-v01@openssh.com"u8.ToArray(), ContentOf("certificate type"));
        Assert.Equal(32, ContentOf("nonce").Length);

        // All of the plain key behind its type of 19 letters: the curve and the point.
        Assert.Equal(PeerKeys.EcdsaP256Host.PublicKey.Blob[(4 + 19)..].ToArray(), ContentOf("key"));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, ContentOf("serial"));
        Assert.Equal(new byte[] { 0, 0, 0, 2 }, ContentOf("role"));
        Assert.Equal("test"u8.ToArray(), ContentOf("key id"));
        Assert.Equal((byte[])[0, 0, 0, 1, .. "a"u8, 0, 0, 0, 2, .. "bc"u8], ContentOf("principals"));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 3 }, ContentOf("valid after"));
        Assert.Equal(new byte[] { 255, 255, 255, 255, 255, 255, 255, 255 }, ContentOf("valid before"));
        Assert.Empty(ContentOf("critical options"));
        Assert.Equal((byte[])[0, 0, 0, 1, .. "x"u8, 0, 0, 0, 1, 9], ContentOf("extensions"));
        Assert.Empty(ContentOf("reserved"));
        Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey.Blob.ToArray(), ContentOf("authority key"));

        byte[] ContentOf(string name) => seen.Single(field => field.Name == name).Content;
    }

    // The blob is put together here from what the hook returned, and the authority's signature is over all of it but itself.
    [Theory]
    [MemberData(nameof(FieldNames))]
    public void What_is_written_in_place_of_a_field_is_signed(string replaced)
    {
        var written = new List<(string Name, byte[] Content)>();
        byte[] signature = [];
        var builder = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, PeerKeys.OtherEd25519Host)
        {
            Field = (name, content) =>
            {
                signature = name == "signature" ? content : signature;
                byte[] put = name == replaced ? [1, 2, 3] : content;
                written.Add((name, put));
                return put;
            },
        };

        byte[] blob = builder.Blob();

        Assert.Equal(Joined(written), blob);
        written.RemoveAt(written.Count - 1);
        Assert.True(PeerKeys.OtherEd25519Host.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, Joined(written), signature));
    }

    [Fact]
    public void What_is_behind_the_end_is_not_signed()
    {
        var plain = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, PeerKeys.OtherEd25519Host);
        var longer = new CertificateBuilder(PeerKeys.Ed25519User.PublicKey, PeerKeys.OtherEd25519Host) { Behind = [0, 7] };

        Assert.Equal((byte[])[.. plain.Blob(), 0, 7], longer.Blob());
    }

    // It reads no certificate whose signature does not hold. One run prints all of them.
    [Fact(Timeout = 120_000)]
    public async Task Ssh_keygen_reads_them()
    {
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        SshPublicKey user = PeerKeys.Ed25519User.PublicKey;
        SshPrivateKey ed25519 = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
        SshPrivateKey ecdsa = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256);
        CertificateBuilder[] builders =
        [
            new(user, ed25519)
            {
                Serial = 7,
                KeyId = "the key id",
                Principals = ["user", "other"],
                ValidAfter = 1_000_000,
                ValidBefore = 1_000_003_600,
                CriticalOptions = [("force-command", [0, 0, 0, 9, .. "/bin/true"u8])],
                Extensions = [("permit-X11-forwarding", []), ("permit-pty", [])],
            },
            new(ed25519.PublicKey, ecdsa)
            {
                Role = 2,
                Serial = ulong.MaxValue,
                KeyId = "h",
                Principals = ["*.example.org"],
            },
            new(ecdsa.PublicKey, PeerKeys.RsaHost)
            {
                Role = 2,
                KeyId = "",
                Principals = [],
            },
        ];
        byte[] lines = Encoding.ASCII.GetBytes(string.Concat(builders.Select(static builder => builder.Line() + "\n")));

        LimitedProgramResult read = await keygen.RunAsync(lines, ["-L", "-f", "-"], ("TZ", "UTC0"));

        Assert.True(read.ExitCode == 0, read.Text);
        string printed = string.Join(
            '\n',
            Encoding
                .ASCII.GetString(read.Output)
                .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        );
        string expected = $"""
            (stdin):1:
            Type: ssh-ed25519-cert-v01@openssh.com user certificate
            Public key: ED25519-CERT {user.Fingerprint}
            Signing CA: ED25519-SK {ed25519.PublicKey.Fingerprint} (using sk-ssh-ed25519@openssh.com)
            Key ID: "the key id"
            Serial: 7
            Valid: from 1970-01-12T13:46:40 to 2001-09-09T02:46:40
            Principals:
            user
            other
            Critical Options:
            force-command /bin/true
            Extensions:
            permit-X11-forwarding
            permit-pty
            (stdin):2:
            Type: sk-ssh-ed25519-cert-v01@openssh.com host certificate
            Public key: ED25519-SK-CERT {ed25519.PublicKey.Fingerprint}
            Signing CA: ECDSA-SK {ecdsa.PublicKey.Fingerprint} (using sk-ecdsa-sha2-nistp256@openssh.com)
            Key ID: "h"
            Serial: 18446744073709551615
            Valid: forever
            Principals:
            *.example.org
            Critical Options: (none)
            Extensions: (none)
            (stdin):3:
            Type: sk-ecdsa-sha2-nistp256-cert-v01@openssh.com host certificate
            Public key: ECDSA-SK-CERT {ecdsa.PublicKey.Fingerprint}
            Signing CA: RSA {PeerKeys.RsaHost.PublicKey.Fingerprint} (using rsa-sha2-512)
            Key ID: ""
            Serial: 0
            Valid: forever
            Principals: (none)
            Critical Options: (none)
            Extensions: (none)
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), printed);
    }

    // The name in front of a blob: of a certificate its type, of a signature its algorithm.
    private static string TypeOf(ReadOnlySpan<byte> blob) => new WireReader(blob, "The blob").ReadText();

    // The fields one behind the other, as the format has them.
    private static byte[] Joined(IEnumerable<(string Name, byte[] Content)> fields)
    {
        using var joined = new WireBuffer();
        foreach ((string name, byte[] content) in fields)
        {
            if (Fields.Single(field => field.Name == name).IsString)
            {
                joined.WriteString(content);
            }
            else
            {
                joined.WriteBytes(content);
            }
        }

        return joined.Span.ToArray();
    }
}
