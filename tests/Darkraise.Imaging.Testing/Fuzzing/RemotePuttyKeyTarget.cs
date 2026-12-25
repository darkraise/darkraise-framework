using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-keys-putty</c> target: a selector byte, then a private key file of PuTTY when the byte is even. When it is
/// odd, the rest is the parts of one behind its MAC, which no change of a file gets past: the algorithm and the public half, each
/// as a string of SSH, then the private half in the clear.
/// </summary>
/// <remarks>
/// <para>
/// The passphrase is <c>fuzz</c>, and the limits allow Argon2 64 KiB of memory, 256 KiB of work and 4 lanes, so a seed must ask
/// for no more.
/// </para>
/// <para>
/// These are findings too: an exception out of showing the public half or the certificate; a file that loads and shows no public
/// half, another one than that of its key, or a certificate over another key; a file that is refused for want of a passphrase
/// although it got one, or for a wrong one although it is not encrypted; and a key that does not sign for its public half.
/// </para>
/// </remarks>
public static class RemotePuttyKeyTarget
{
    /// <summary>
    /// The largest input run: a file with an RSA key of 16,384 bits, the longest that is taken, needs 10 KiB, and a certificate
    /// over it by an authority of the same size 6 KiB more.
    /// </summary>
    public const int MaxInputBytes = 32_768;

    // No buffer is longer than the file, but for the memory of Argon2, which only the ceiling of the heap counts: 64 KiB of 24
    // times this.
    private const int MaxRequest = 65_536;

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-keys-putty",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemotePuttyKeyTarget.cs",
                "src/Darkraise/Remote/RemoteSecret.cs",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Cryptography/Argon2.cs",
                "src/Darkraise/Remote/Cryptography/Blake2b.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Point.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Scalar.cs",
                "src/Darkraise/Remote/Cryptography/Field25519.cs",
                "src/Darkraise/Remote/Cryptography/KernelAcceleration.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            "remote-ssh-keys-putty.dict",
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static ReadOnlySpan<byte> Data => "fuzz"u8;

    private static ReadOnlySpan<byte> Passphrase => "fuzz"u8;

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        bool isFile = input.Span[0] % 2 == 0;
        ReadOnlyMemory<byte> rest = input[1..];
        RemoteRun.Counted(() =>
        {
            var limits = new RemoteLimits
            {
                MaxKeyDerivationMemory = 64 * 1024,
                MaxKeyDerivationWork = 256 * 1024,
                MaxKeyDerivationParallelism = 4,
            };
            if (isFile)
            {
                ReadFile(rest.Span, limits);
            }
            else
            {
                ReadParts(rest.Span, limits);
            }
        });
    }

    private static void ReadFile(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        SshPublicKey? shown;
        SshCertificate? certificate;
        bool isEncrypted;
        try
        {
            shown = PuttyKeyFile.ReadPublicHalf(file, limits);
            certificate = PuttyKeyFile.ReadCertificate(file, limits);
            isEncrypted = PuttyKeyFile.IsEncrypted(file);
        }
        catch (RemoteException e)
        {
            // They say no with null and never with an exception, whose type would pass for a refusal here.
            throw new InvalidOperationException("Showing what a file has in the clear threw.", e);
        }

        using var passphrase = new RemoteSecret(Passphrase);
        using SshPrivateKey key = Read(file, passphrase, isEncrypted, limits);
        Require(PuttyKeyFile.Matches(file), "A file loads that does not start as PuTTY's do.");
        Require(key.PublicKey.Equals(shown), "A file shows another public half than that of its key, or none.");
        Require(certificate is null || certificate.Key.Equals(key.PublicKey), "A file shows a certificate over another key.");
        RequireSigns(key);
    }

    private static SshPrivateKey Read(ReadOnlySpan<byte> file, RemoteSecret passphrase, bool isEncrypted, RemoteLimits limits)
    {
        try
        {
            return PuttyKeyFile.Read(file, passphrase, limits, CancellationToken.None);
        }
        catch (SshKeyException e)
            when (e.Reason == SshKeyError.PassphraseRequired || (e.Reason == SshKeyError.WrongPassphrase && !isEncrypted))
        {
            throw new InvalidOperationException("A file is refused for a passphrase that it was given or does not need.", e);
        }
    }

    private static void ReadParts(ReadOnlySpan<byte> parts, RemoteLimits limits)
    {
        var reader = new WireReader(parts, "The input");
        string algorithm = reader.ReadText();
        ReadOnlySpan<byte> publicBlob = reader.ReadString();
        ReadOnlySpan<byte> privatePart = reader.ReadBytes(reader.Remaining);
        using SshPrivateKey key = PuttyKeyFile.ReadPrivatePart(algorithm, publicBlob, privatePart, "fuzz", limits);

        // The blob is the key itself, or a certificate that has the key in it.
        Require(
            key.PublicKey.KeyType == algorithm
                ? key.PublicKey.Blob.Span.SequenceEqual(publicBlob)
                : SshCertificate.FromBlob(publicBlob, limits).Key.Equals(key.PublicKey),
            "A private half was read beside the public half of another key."
        );
        RequireSigns(key);
    }

    private static void RequireSigns(SshPrivateKey key)
    {
        foreach (SshSignatureAlgorithm algorithm in key.PublicKey.SignatureAlgorithms)
        {
            Require(
                key.PublicKey.Verify(algorithm, Data, key.Sign(algorithm, Data)),
                "A key was read that does not sign for its public half."
            );
        }
    }

    private static void Require(bool holds, string finding)
    {
        if (!holds)
        {
            throw new InvalidOperationException(finding);
        }
    }
}
