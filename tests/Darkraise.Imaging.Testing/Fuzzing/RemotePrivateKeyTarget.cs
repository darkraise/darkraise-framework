using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-keys-private</c> target: a selector byte, then a private key file. <c>selector % 6</c> is 0 for a whole
/// file as text, which may be one of PuTTY. From 1 to 5 the rest is what a PEM block holds, and the target writes the block
/// around it: OpenSSH's own format, PKCS#8, encrypted PKCS#8, PKCS#1 or SEC 1. A changed byte then changes one field, which in
/// base64 it rarely does.
/// </summary>
/// <remarks>
/// <para>
/// The passphrase is the one the seeds were encrypted with, and the limits allow one round of bcrypt, 1,000 iterations of
/// PBKDF2, and Argon2 64 KiB of memory, 256 KiB of work and 4 lanes. One seed asks Argon2 for more, and is refused.
/// </para>
/// <para>
/// These are findings too: a file that shows another public half than that of its key, or none although it is not encrypted; an
/// exception out of showing it; and a key that does not sign for its public half.
/// </para>
/// </remarks>
public static class RemotePrivateKeyTarget
{
    /// <summary>
    /// The largest input run: an RSA key of 16,384 bits, the longest the readers take, needs 13 KiB as text, and a larger input
    /// would only be decoded and copied.
    /// </summary>
    public const int MaxInputBytes = 32_768;

    // No buffer is longer than the text of the largest input, a third longer than what it holds.
    private const int MaxRequest = 65_536;
    private const int Forms = 6;
    private const string Passphrase = "correct horse";

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-keys-private",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemotePrivateKeyTarget.cs",
                "src/Darkraise/Remote/RemoteSecret.cs",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Cryptography/AesCtr.cs",
                "src/Darkraise/Remote/Cryptography/Argon2.cs",
                "src/Darkraise/Remote/Cryptography/BcryptPbkdf.cs",
                "src/Darkraise/Remote/Cryptography/Blake2b.cs",
                "src/Darkraise/Remote/Cryptography/Blowfish.cs",
                "src/Darkraise/Remote/Cryptography/ChaCha20.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Point.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Scalar.cs",
                "src/Darkraise/Remote/Cryptography/Field25519.cs",
                "src/Darkraise/Remote/Cryptography/KernelAcceleration.cs",
                "src/Darkraise/Remote/Cryptography/Poly1305.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            "remote-ssh-keys-private.dict",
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
        int form = input.Span[0] % Forms;
        ReadOnlySpan<byte> rest = input.Span[1..];
        byte[] file = form == 0 ? rest.ToArray() : PemEncoding.WriteUtf8(LabelOf(form), rest);
        RemoteRun.Counted(() => Read(file));
    }

    private static ReadOnlySpan<byte> LabelOf(int form) =>
        form switch
        {
            1 => "OPENSSH PRIVATE KEY"u8,
            2 => "PRIVATE KEY"u8,
            3 => "ENCRYPTED PRIVATE KEY"u8,
            4 => "RSA PRIVATE KEY"u8,
            _ => "EC PRIVATE KEY"u8,
        };

    private static void Read(byte[] file)
    {
        var limits = new RemoteLimits
        {
            MaxKeyFileLength = MaxRequest,
            MaxKeyDerivationRounds = 1,
            MaxKeyDerivationIterations = 1_000,
            MaxKeyDerivationMemory = 64 * 1024,
            MaxKeyDerivationWork = 256 * 1024,
            MaxKeyDerivationParallelism = 4,
        };
        SshPublicKey? shown = Show(file, limits);
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        using SshPrivateKey key = SshPrivateKey.Parse(file, passphrase, limits);
        Require(
            shown is null ? PemKeyFile.IsEncrypted(file) : shown.Equals(key.PublicKey),
            "A file shows another public half than that of its key, or hides one that is not encrypted."
        );
        foreach (SshSignatureAlgorithm algorithm in key.PublicKey.SignatureAlgorithms)
        {
            Require(
                key.PublicKey.Verify(algorithm, Data, key.Sign(algorithm, Data)),
                "A key was read that does not sign for its public half."
            );
        }
    }

    // It says no with null and never with an exception, whose type would pass for a refusal here.
    private static SshPublicKey? Show(byte[] file, RemoteLimits limits)
    {
        try
        {
            return SshPrivateKey.ReadPublicHalf(file, limits);
        }
        catch (RemoteException e)
        {
            throw new InvalidOperationException("Showing the public half of a file threw.", e);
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
