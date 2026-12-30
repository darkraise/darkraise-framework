using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-keys-public</c> target: a selector byte, then what a server or a file supplies. <c>selector % 3</c> takes
/// the rest as the blob of a key, which then judges a signature of the right form, so that whatever numbers it holds reach the
/// platform; as the line of a <c>.pub</c> file; or as a signature blob, which a fixed key judges: <c>selector / 3 % 5</c> is
/// Ed25519, ECDSA over P-256, P-384 or P-521, or RSA.
/// </summary>
/// <remarks>
/// These are findings too: a key whose blob or text is not the one it was read from; an RSA key with a number that has a
/// needless zero byte, since one key would have two blobs; a line that <see cref="SshPublicKey.Parse"/> takes and
/// <see cref="SshPublicKey.TryParse"/> does not, or the other way round; a signature that holds under two algorithms, for other
/// data or with a byte behind it.
/// </remarks>
public static class RemotePublicKeyTarget
{
    /// <summary>
    /// The largest input run: the longest key the reader knows takes 2 KiB, and a larger input would only be copied.
    /// </summary>
    public const int MaxInputBytes = 16_384;

    // Reading a key rents nothing. The ceiling of the heap, 24 times this, is what bounds it.
    private const long MaxRequest = 65_536;

    // The public halves of keys that ssh-keygen made. They signed Data in the seeds, and the private halves exist no more.
    private static readonly string[] Keys =
    [
        "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIG68KhVTJQsjTbxzE6pXYudokwwhLuYY3+6m22r4du5K",
        "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBABunMLj2pjS5Z+2YyQYgc/dPlsd"
            + "jbcD2aQajFTGtQ1rydwJHvSMqUVybDEYTUJx3a//+r8g+wz2QxzCCXfi0+M=",
        "ecdsa-sha2-nistp384 AAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAAAIbmlzdHAzODQAAABhBJIQxaorZhI8pU/yj3V6koYGcLw6"
            + "L3h4hNfWjcr6YTrbhI8D+fHRZGDRGZnIE1EK/VsHAoxNjce4ZN4U6HUEippNh0ost3t5hS6+CEFMTelj0FoqZoNCDlvT0SIBtiiy"
            + "rA==",
        "ecdsa-sha2-nistp521 AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAAAIbmlzdHA1MjEAAACFBAHYwQ3A3IcuLVs5KkNe8rvWSWXb"
            + "vTakL2srZoeDWTx0GLNw4Z8KiyzXbM7pt2zt9mGc2f67N2s/9NZqKDpg2BSUhwHt7DvwO5quK04FsJEaXI5un3mqKjHj/w4JNhIR"
            + "1J2YkNzWNuYU6UQNIV3QAhxUU5fl+xHrLXVxlbFz+9g4LhL5WA==",
        "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAQC3f5CCBUbEBCQIThAHCeGqwfN8YNanuKCbBFGViuNfl8hPoXciV8in77is+SjO"
            + "W3JY0jI71HRDdv6LfW98VBdg6vjAfkWKAFCDDi727EFbP6gyULhsXcJzOyx9cd4S9GDJU7OWlQQ6ByAUrqYhmJamKsCNzvlhc/0p"
            + "YAWRo9g6yc6YsGhsvuGWu60YU+6qjdUYQTEN4t1rPSEwsYOV4HU+MtKwvM+Mx5Q41x/EFNkNQl87BmvMtbktL4CDcymoAIajD0dn"
            + "dqnRkJFZRWxd19toZe1q5L6uJJ9vRBS10XRWNPmfZuPDS7ngGKwXy9lxB4JP61i52y57YGmLO376jTCX",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-keys-public",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemotePublicKeyTarget.cs",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Cryptography/Ed25519.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Point.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Scalar.cs",
                "src/Darkraise/Remote/Cryptography/Field25519.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            "remote-ssh-keys-public.dict",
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
            switch (selector % 3)
            {
                case 0:
                    ReadBlob(rest.Span);
                    break;
                case 1:
                    ReadLine(Encoding.UTF8.GetString(rest.Span));
                    break;
                default:
                    Judge(SshPublicKey.Parse(Keys[selector / 3 % Keys.Length]), rest.Span);
                    break;
            }
        });
    }

    private static void ReadBlob(ReadOnlySpan<byte> blob)
    {
        SshPublicKey key = SshPublicKey.FromBlob(blob);
        Require(key.Blob.Span.SequenceEqual(blob), "A key has another blob than the one it was read from.");
        SshPublicKey again = SshPublicKey.Parse(key.ToString());
        Require(again.Equals(key) && again.Fingerprint == key.Fingerprint, "A key does not come back from its own text.");
        Require(
            key.IsSupported == (key.KeySize > 0) && key.IsSupported == (key.SignatureAlgorithms.Count > 0),
            "A key is known and unknown at once."
        );
        Require(
            key.KeyType != "ssh-rsa" || HasShortestNumbers(blob),
            "An RSA key was read from numbers with a needless zero byte."
        );
        foreach (SshSignatureAlgorithm algorithm in key.SignatureAlgorithms)
        {
            // Whether it holds is of no interest. A hostile server has the key and the signature to choose.
            _ = key.Verify(algorithm, Data, SignatureFor(algorithm));
        }
    }

    private static void ReadLine(string line)
    {
        bool isKey = SshPublicKey.TryParse(line, out SshPublicKey? tried);
        SshPublicKey parsed;
        try
        {
            parsed = SshPublicKey.Parse(line);
        }
        catch (SshKeyException e) when (isKey)
        {
            throw new InvalidOperationException("Parse refuses a line that TryParse takes.", e);
        }

        Require(parsed.Equals(tried), "TryParse refuses a line that Parse takes, or reads another key from it.");
    }

    private static void Judge(SshPublicKey key, ReadOnlySpan<byte> signature)
    {
        int held = 0;
        foreach (SshSignatureAlgorithm algorithm in key.SignatureAlgorithms)
        {
            if (key.Verify(algorithm, Data, signature))
            {
                held++;
                Require(!key.Verify(algorithm, Data, [.. signature, 0]), "A signature holds with a byte behind it.");
                Require(!key.Verify(algorithm, Data[1..], signature), "A signature holds for other data.");
            }
        }

        Require(held < 2, "A signature holds under two algorithms.");
    }

    // A signature blob in the form of the algorithm, whose numbers are small and none of them zero, so that the platform and
    // the kernel do not refuse it at a glance.
    private static byte[] SignatureFor(SshSignatureAlgorithm algorithm)
    {
        using var value = new WireBuffer();
        switch (algorithm)
        {
            case SshSignatureAlgorithm.Ed25519 or SshSignatureAlgorithm.SecurityKeyEd25519:
                value.WriteBytes([.. Enumerable.Repeat((byte)1, 64)]);
                break;
            case SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256 or SshSignatureAlgorithm.RsaSha1:
                value.WriteByte(2);
                break;
            default:
                value.WriteUnsignedMpint([1]);
                value.WriteUnsignedMpint([1]);
                break;
        }

        using var blob = new WireBuffer();
        blob.WriteText(SshSignatureAlgorithms.NameOf(algorithm));
        blob.WriteString(value.Span);
        if (algorithm is SshSignatureAlgorithm.SecurityKeyEd25519 or SshSignatureAlgorithm.SecurityKeyEcdsaNistP256)
        {
            // The flags of a device that was touched, and its counter.
            blob.WriteByte(1);
            blob.WriteUInt32(1);
        }

        return blob.Span.ToArray();
    }

    // Reads the numbers behind the type for itself: neither may be negative or start with a zero byte that its value does not
    // need.
    private static bool HasShortestNumbers(ReadOnlySpan<byte> blob)
    {
        ReadOnlySpan<byte> rest = blob[(sizeof(int) + "ssh-rsa".Length)..];
        while (!rest.IsEmpty)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(rest);
            ReadOnlySpan<byte> number = rest.Slice(sizeof(int), length);
            if (number[0] >= 0x80 || (number[0] == 0 && number[1] < 0x80))
            {
                return false;
            }

            rest = rest[(sizeof(int) + length)..];
        }

        return true;
    }

    private static void Require(bool holds, string finding)
    {
        if (!holds)
        {
            throw new InvalidOperationException(finding);
        }
    }
}
