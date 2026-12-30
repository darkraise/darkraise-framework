using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-keys-certificate</c> target: a selector byte, then what a host, an agent or a file supplies.
/// <c>selector % 4</c> takes the rest as the blob of a certificate that is read without its signature and then judged for a host
/// that trusts its own authority; as the same blob, read with its signature; as the text of a <c>-cert.pub</c> file; or as a
/// signature blob, which a fixed security key judges: <c>selector / 4 % 2</c> is Ed25519 or ECDSA over P-256.
/// </summary>
/// <remarks>
/// These are findings too: a certificate that vouches for a host without a verified signature; one whose signature was not
/// verified for another reason than the three there are; one whose blob, type or key is not what it was read from, or that is
/// read with a byte behind it; and a signature of a security key that holds for other data, or with other flags, another
/// counter or a byte behind it.
/// </remarks>
public static class RemoteCertificateTarget
{
    /// <summary>
    /// The largest input run: a certificate over the longest key by the longest authority takes 8 KiB, and a larger input would
    /// only be copied.
    /// </summary>
    public const int MaxInputBytes = 16_384;

    // Reading a certificate rents a copy of the certified key alone. The ceiling of the heap, 24 times this, bounds the rest.
    private const long MaxRequest = 65_536;

    // The public halves of two key pairs in software, made for this. They signed Data in the seeds as a security key does, and
    // the private halves exist no more.
    private static readonly string[] SecurityKeys =
    [
        "sk-ssh-ed25519@openssh.com AAAAGnNrLXNzaC1lZDI1NTE5QG9wZW5zc2guY29tAAAAIPJ5q1naR5GcbPYi4mUOQUCcetTnU"
            + "dIeXy0je/CvsgOxAAAABHNzaDo=",
        "sk-ecdsa-sha2-nistp256@openssh.com AAAAInNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20AAAAIbmlzdHAyN"
            + "TYAAABBBFpGWxXlinHjUymmvKSZgXTyVsY986S3HdCLOyAhk39CHSt9itOPprCf9cTdMv7SSVwD9Op9DF9nBP46VTUUCroAAAAEc3NoOg==",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-keys-certificate",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteCertificateTarget.cs",
                "src/Darkraise/Remote/RemotePattern.cs",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Cryptography/Ed25519.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Point.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Scalar.cs",
                "src/Darkraise/Remote/Cryptography/Field25519.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            "remote-ssh-keys-certificate.dict",
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static ReadOnlySpan<byte> Data => "fuzz"u8;

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        byte selector = input.Span[0];
        ReadOnlyMemory<byte> rest = input[1..];
        RemoteRun.Counted(() =>
        {
            switch (selector % 4)
            {
                case 0:
                    ReadUnverified(rest.Span);
                    break;
                case 1:
                    ReadVerified(rest.Span);
                    break;
                case 2:
                    ReadText(Encoding.UTF8.GetString(rest.Span));
                    break;
                default:
                    Judge(SshPublicKey.Parse(SecurityKeys[selector / 4 % SecurityKeys.Length]), rest.Span);
                    break;
            }
        });
    }

    private static void ReadUnverified(ReadOnlySpan<byte> blob)
    {
        SshCertificate certificate = SshCertificate.ReadUnverified(blob, RemoteLimits.Default);
        RequireSame(certificate, blob);
        Require(!certificate.IsSignatureVerified, "A certificate is verified whose signature nobody has looked at.");
        Require(
            Check(certificate) == HostCertificateProblem.AlgorithmNotAllowed,
            "A certificate whose signature nobody has looked at has another problem first."
        );
    }

    private static void ReadVerified(ReadOnlySpan<byte> blob)
    {
        SshCertificate certificate = SshCertificate.FromBlob(blob);
        RequireSame(certificate, blob);
        HostCertificateProblem problem = Check(certificate);
        if (certificate.AuthorityAlgorithm is { } algorithm)
        {
            Require(certificate.IsSignatureVerified, "A certificate was verified and says that it was not.");
            Require(certificate.Authority.SignatureAlgorithms.Contains(algorithm), "An authority signed as another type of key.");
        }
        else
        {
            Require(
                !certificate.Authority.IsSupported
                    || certificate.Authority.KeyType is "ssh-rsa" or "sk-ecdsa-sha2-nistp256@openssh.com",
                "A signature that could have been checked was not."
            );
            Require(
                problem == HostCertificateProblem.AlgorithmNotAllowed,
                "An unverified certificate has another problem first."
            );
        }

        Require(
            problem != HostCertificateProblem.None
                || certificate
                    is {
                        IsSignatureVerified: true,
                        Role: SshCertificateRole.Host,
                        Principals.Count: > 0,
                        CriticalOptions.Count: 0
                    },
            "A certificate vouches for a host that it cannot name."
        );
    }

    private static void ReadText(string text)
    {
        SshCertificate certificate = SshCertificate.Parse(text);
        string type = SshSignatureAlgorithms.CertificateTypeOf(certificate.Key.KeyType);
        SshCertificate again = SshCertificate.Parse($"{type} {Convert.ToBase64String(certificate.Blob.Span)}");
        Require(again.Blob.Span.SequenceEqual(certificate.Blob.Span), "A certificate does not come back from its own text.");
        Require(
            again.IsSignatureVerified == certificate.IsSignatureVerified,
            "A signature holds at one time and not at another."
        );
    }

    // What holds of every certificate that was read, whoever signed it.
    private static void RequireSame(SshCertificate certificate, ReadOnlySpan<byte> blob)
    {
        Require(certificate.Blob.Span.SequenceEqual(blob), "A certificate has another blob than the one it was read from.");
        byte[] type = Encoding.ASCII.GetBytes(SshSignatureAlgorithms.CertificateTypeOf(certificate.Key.KeyType));
        Require(blob[sizeof(int)..].StartsWith(type), "A certificate is over a key of another type than it says.");
        Require(certificate.Key.IsSupported, "A certificate is over a key that nobody here knows.");
        Require(
            SshPublicKey.FromBlob(certificate.Key.Blob.Span).Equals(certificate.Key),
            "The certified key does not come back."
        );
        try
        {
            _ = SshCertificate.ReadUnverified([.. blob, 0], RemoteLimits.Default);
        }
        catch (SshKeyException)
        {
            return;
        }

        throw new InvalidOperationException("A certificate is read with a byte behind it.");
    }

    // For a host that trusts the authority the certificate names, which is the most that a forger can hope for.
    private static HostCertificateProblem Check(SshCertificate certificate)
    {
        var context = new HostKeyContext(new RemoteEndpoint("example.org", 22), certificate.Key) { Certificate = certificate };
        return context.CheckCertificate([certificate.Authority], DateTimeOffset.UnixEpoch.AddYears(56));
    }

    private static void Judge(SshPublicKey key, ReadOnlySpan<byte> signature)
    {
        SshSignatureAlgorithm algorithm = key.SignatureAlgorithms[0];
        if (!key.Verify(algorithm, Data, signature))
        {
            return;
        }

        Require(!key.Verify(algorithm, Data, [.. signature, 0]), "A signature holds with a byte behind it.");
        Require(!key.Verify(algorithm, Data[1..], signature), "A signature holds for other data.");
        byte[] changed = [.. signature];
        changed[^1] ^= 1;
        Require(!key.Verify(algorithm, Data, changed), "A signature holds with another counter.");
        changed = [.. signature];
        changed[^5] ^= 1;
        Require(!key.Verify(algorithm, Data, changed), "A signature holds with other flags.");
    }

    private static void Require(bool holds, string finding)
    {
        if (!holds)
        {
            throw new InvalidOperationException(finding);
        }
    }
}
