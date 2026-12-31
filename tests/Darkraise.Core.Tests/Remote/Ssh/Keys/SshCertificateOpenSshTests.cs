using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// The reader and the tests' own writer against the ssh-keygen that is installed: what it signs is read as it prints it, and it
// reads what CertificateBuilder signs. ssh-keygen certifies the public half of a security key without the device. A run signs
// for all keys, and one prints all certificates of a file.
public sealed class SshCertificateOpenSshTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-certify-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = 60_000)]
    public async Task What_ssh_keygen_signs_is_read_as_it_prints_it()
    {
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        string[] keys = [.. OpenSshKey.All.Select((sample, i) => Write($"k{i}.pub", sample.Line + "\n"))];
        (string File, string[] Options)[] authorities =
        [
            (PeerKeys.Ed25519UserFile, ["-n", "alice,root", "-O", "force-command=/bin/true", "-O", "no-pty"]),
            (OpenSshKeyFileTests.P384 + "\n", ["-h", "-n", "web1.example.org,*.example.net", "-V", "always:20270101000000"]),
            (PeerKeys.RsaUserFile, ["-V", "20260101000000:forever", "-O", "clear", "-O", "verify-required"]),
        ];

        List<string> lines = [];
        for (int i = 0; i < authorities.Length; i++)
        {
            (string file, string[] options) = authorities[i];
            string authority = WritePrivate($"authority{i}", file);
            string[] arguments = ["-q", "-s", authority, "-I", $"id {i}", "-z", $"{i + 7}", .. options, .. keys];
            await RunAsync(keygen, arguments);

            // The next authority writes to the same names.
            foreach (string key in keys)
            {
                lines.Add((await File.ReadAllTextAsync(key[..^".pub".Length] + "-cert.pub", Token)).TrimEnd());
            }
        }

        await AssertPrintsAsync(keygen, lines);
        SshCertificate[] certificates = [.. lines.Select(line => SshCertificate.Parse(line))];
        Assert.Equal(authorities.Length * keys.Length, certificates.Length);
        Assert.All(certificates, certificate => Assert.True(certificate.IsSignatureVerified));
        Assert.Equal(
            Enumerable
                .Repeat(OpenSshKey.All, authorities.Length)
                .SelectMany(samples => samples)
                .Select(sample => sample.Fingerprint),
            certificates.Select(certificate => certificate.Key.Fingerprint)
        );
    }

    [Fact(Timeout = 60_000)]
    public async Task Ssh_keygen_reads_what_the_tests_sign()
    {
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        (SshPrivateKey Key, SshSignatureAlgorithm Algorithm)[] authorities =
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

        List<string> lines = [];
        foreach ((SshPrivateKey authority, SshSignatureAlgorithm algorithm) in authorities)
        {
            foreach (OpenSshKey sample in OpenSshKey.All)
            {
                var builder = new CertificateBuilder(SshPublicKey.Parse(sample.Line), authority)
                {
                    Role = 1 + ((uint)lines.Count % 2),
                    Serial = ulong.MaxValue - (ulong)lines.Count,
                    KeyId = $"certificate {lines.Count}",
                    Principals = ["one", "*.example.org"],
                    ValidAfter = 1_767_225_600,
                    ValidBefore = 1_798_761_600,
                    CriticalOptions = [("force-command", KeyWire.Text("/bin/true"))],
                    Extensions = [("permit-pty", [])],
                    SignsWith = algorithm,
                };
                lines.Add(builder.Line($"by {algorithm}"));
            }
        }

        // What an authority may leave out: whom it is for, what it is called and every option.
        foreach (uint role in new uint[] { 1, 2 })
        {
            var empty = new CertificateBuilder(SshPublicKey.Parse(OpenSshKey.Ed25519.Line), PeerKeys.Ed25519Host)
            {
                Role = role,
                KeyId = "",
                Principals = [],
            };
            lines.Add(empty.Line());
        }

        await AssertPrintsAsync(keygen, lines);
    }

    // ssh-keygen verifies the signature of a certificate before it prints it, and says so of one that it does not take.
    private async Task AssertPrintsAsync(LimitedProgram keygen, List<string> lines)
    {
        string file = Write("all-cert.pub", string.Concat(lines.Select(line => line + "\n")));
        LimitedProgramResult result = await RunAsync(keygen, "-L", "-f", file);
        string[] printed = [.. result.Text.ReplaceLineEndings("\n").Split("Type: ")[1..].Select(section => SummaryOf(section))];
        string[] read = [.. lines.Select(line => SummaryOf(SshCertificate.Parse(line)))];
        Assert.Equal(string.Join('\n', printed), string.Join('\n', read));
        Assert.Equal(lines.Count, printed.Length);
    }

    // One line of what -L prints of a certificate behind "Type: ". Of the options it prints what they hold too, and the names of
    // the kinds of keys differ between its versions.
    private static string SummaryOf(string section)
    {
        string[] lines = [.. section.Split('\n').Select(line => line.Trim())];
        string Value(string name) =>
            lines.First(line => line.StartsWith(name + ":", StringComparison.Ordinal))[(name.Length + 1)..].Trim();
        string[] Below(string name, string next)
        {
            int start = Array.FindIndex(lines, line => line.StartsWith(name + ":", StringComparison.Ordinal));
            int end = Array.FindIndex(lines, line => line.StartsWith(next + ":", StringComparison.Ordinal));
            return lines[start].EndsWith("(none)", StringComparison.Ordinal) ? [] : lines[(start + 1)..end];
        }

        string[] authority = Value("Signing CA").Split(' ');
        return Join(
            lines[0],
            Value("Public key").Split(' ')[1],
            authority[1],
            authority[^1].TrimEnd(')'),
            Value("Key ID"),
            Value("Serial"),
            Value("Valid"),
            Below("Principals", "Critical Options"),
            Below("Critical Options", "Extensions").Select(option => option.Split(' ')[0])
        );
    }

    private static string SummaryOf(SshCertificate certificate)
    {
        string? after = TextOf(certificate.ValidAfter);
        string? before = TextOf(certificate.ValidBefore);
        return Join(
            $"{TypeOf(certificate)} {(certificate.Role == SshCertificateRole.Host ? "host" : "user")} certificate",
            certificate.Key.Fingerprint,
            certificate.Authority.Fingerprint,
            certificate.AuthorityAlgorithm is { } algorithm ? SshSignatureAlgorithms.NameOf(algorithm) : "nothing",
            $"\"{certificate.KeyId}\"",
            certificate.Serial.ToString(CultureInfo.InvariantCulture),
            (after, before) switch
            {
                (null, null) => "forever",
                (null, _) => $"before {before}",
                (_, null) => $"after {after}",
                _ => $"from {after} to {before}",
            },
            certificate.Principals,
            certificate.CriticalOptions
        );
    }

    private static string Join(
        string type,
        string key,
        string authority,
        string algorithm,
        string keyId,
        string serial,
        string valid,
        IEnumerable<string> principals,
        IEnumerable<string> options
    ) =>
        string.Join(
            " | ",
            type,
            key,
            authority,
            algorithm,
            keyId,
            serial,
            valid,
            string.Join(',', principals),
            string.Join(',', options)
        );

    // The type that stands in the blob itself.
    private static string TypeOf(SshCertificate certificate)
    {
        ReadOnlySpan<byte> blob = certificate.Blob.Span;
        return Encoding.ASCII.GetString(blob.Slice(4, blob[3]));
    }

    private static string? TextOf(DateTimeOffset? time) => time?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    // It asks an agent for the key of an authority first. This one does not exist, so the user's own is never asked. The times it
    // is given and those it prints are in the time zone of its environment.
    private async Task<LimitedProgramResult> RunAsync(LimitedProgram keygen, params string[] arguments)
    {
        LimitedProgramResult result = await keygen.RunAsync(
            [],
            arguments,
            ("SSH_AUTH_SOCK", Path.Combine(_folder.FullName, "no-agent")),
            ("TZ", "UTC0")
        );
        Assert.True(result.ExitCode == 0, $"{string.Join(' ', arguments)}: {result.Text}");
        return result;
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ssh-keygen ignores a private key that anybody else may read.
    private string WritePrivate(string name, string text)
    {
        string path = Write(name, text);
        if (OperatingSystem.IsWindows())
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(
                new FileSystemAccessRule(
                    WindowsIdentity.GetCurrent().User!,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow
                )
            );
            new FileInfo(path).SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return path;
    }
}
