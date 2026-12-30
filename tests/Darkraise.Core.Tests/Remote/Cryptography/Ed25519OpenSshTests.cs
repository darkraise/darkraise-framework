using System.Buffers.Binary;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

// The kernel against OpenSSH's ssh-keygen, because .NET 10 has no Ed25519 to compare it with. The files are the unencrypted
// private key of OpenSSH's PROTOCOL.key and the signature of its PROTOCOL.sshsig. Every run makes a new key, and a failure
// names its seed.
public sealed class Ed25519OpenSshTests : IDisposable
{
    private const string Principal = "tester";
    private const string Purpose = "test@darkraise.invalid";

    private readonly byte[] _message = "a message of the kernel's test\n"u8.ToArray();
    private readonly byte[] _seed = RandomNumberGenerator.GetBytes(Ed25519.SeedSize);
    private readonly byte[] _publicKey = new byte[Ed25519.PublicKeySize];
    private readonly DirectoryInfo _folder;

    public Ed25519OpenSshTests()
    {
        Ed25519.PublicKey(_seed, _publicKey);
        _folder = Directory.CreateTempSubdirectory("darkraise-ed25519-");
    }

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task Ssh_keygen_verifies_a_signature_of_the_kernel_and_refuses_it_altered()
    {
        byte[] signature = Sign();

        LimitedProgramResult verified = await VerifyAsync(signature);
        Assert.True(verified.ExitCode == 0 && verified.Text.Contains("Good", StringComparison.Ordinal), Describe(verified.Text));

        signature[63] ^= 1;
        LimitedProgramResult refused = await VerifyAsync(signature);
        Assert.True(
            refused.ExitCode != 0 && refused.Text.Contains("incorrect signature", StringComparison.Ordinal),
            Describe(refused.Text)
        );
        Assert.False(Ed25519.Verify(_publicKey, SignedData(), signature), Describe("the kernel accepted it"));
    }

    [Fact]
    public async Task The_kernel_verifies_a_signature_of_ssh_keygen_and_refuses_it_altered()
    {
        string messageFile = Path.Combine(_folder.FullName, "message");
        await File.WriteAllBytesAsync(messageFile, _message, TestContext.Current.CancellationToken);

        LimitedProgramResult signed = await RunAsync([], "-Y", "sign", "-f", WritePrivateKey(), "-n", Purpose, messageFile);
        Assert.True(signed.ExitCode == 0, Describe(signed.Text));
        byte[] signature = ReadSignature(messageFile + ".sig");
        Assert.True(Ed25519.Verify(_publicKey, SignedData(), signature), Describe("the kernel refused it"));

        // Nothing in the algorithm is random, so both sides make the same signature.
        Assert.True(Sign().AsSpan().SequenceEqual(signature), Describe("the kernel made another signature"));

        signature[0] ^= 1;
        Assert.False(Ed25519.Verify(_publicKey, SignedData(), signature), Describe("the kernel accepted it"));
    }

    private byte[] Sign()
    {
        byte[] signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(_seed, _publicKey, SignedData(), signature);
        return signature;
    }

    // What the signature of a file covers: not its bytes but their hash, with the purpose the signature is for.
    private byte[] SignedData() =>
        [.. "SSHSIG"u8, .. Text(Purpose), .. Text(""), .. Text("sha512"), .. Field(SHA512.HashData(_message))];

    private byte[] PublicKeyBlob() => [.. Text("ssh-ed25519"), .. Field(_publicKey)];

    private async Task<LimitedProgramResult> VerifyAsync(byte[] signature)
    {
        byte[] blob =
        [
            .. "SSHSIG"u8,
            .. Number(1),
            .. Field(PublicKeyBlob()),
            .. Text(Purpose),
            .. Text(""),
            .. Text("sha512"),
            .. Field([.. Text("ssh-ed25519"), .. Field(signature)]),
        ];
        string signatureFile = Path.Combine(_folder.FullName, "signature");
        await File.WriteAllTextAsync(signatureFile, Armour("SSH SIGNATURE", blob), TestContext.Current.CancellationToken);
        string signersFile = Path.Combine(_folder.FullName, "signers");
        string signer = $"{Principal} ssh-ed25519 {Convert.ToBase64String(PublicKeyBlob())}\n";
        await File.WriteAllTextAsync(signersFile, signer, TestContext.Current.CancellationToken);
        return await RunAsync(_message, "-Y", "verify", "-f", signersFile, "-I", Principal, "-n", Purpose, "-s", signatureFile);
    }

    private static byte[] ReadSignature(string path)
    {
        string armour = File.ReadAllText(path);
        byte[] blob = Convert.FromBase64String(armour[PemEncoding.Find(armour).Base64Data]);

        // The signature is the last 64 bytes, behind its own length.
        Assert.Equal(Number(Ed25519.SignatureSize), blob[^(Ed25519.SignatureSize + 4)..^Ed25519.SignatureSize]);
        return blob[^Ed25519.SignatureSize..];
    }

    private string WritePrivateKey()
    {
        // Two equal numbers let a reader see that decryption worked, and the padding counts from 1 to a multiple of 8 bytes.
        List<byte> keys =
        [
            .. Number(0x5EED),
            .. Number(0x5EED),
            .. PublicKeyBlob(),
            .. Field([.. _seed, .. _publicKey]),
            .. Text("darkraise test key"),
        ];
        for (byte padding = 1; keys.Count % 8 != 0; padding++)
        {
            keys.Add(padding);
        }

        byte[] file =
        [
            .. "openssh-key-v1\0"u8,
            .. Text("none"),
            .. Text("none"),
            .. Text(""),
            .. Number(1),
            .. Field(PublicKeyBlob()),
            .. Field([.. keys]),
        ];
        string path = Path.Combine(_folder.FullName, "key");
        File.WriteAllText(path, Armour("OPENSSH PRIVATE KEY", file));

        // ssh-keygen ignores a private key that anybody else may read.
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

    // Signing asks the agent for the key first. This one does not exist, so the user's own is never asked.
    private Task<LimitedProgramResult> RunAsync(byte[] input, params string[] arguments) =>
        LimitedProgram
            .Require("ssh-keygen")
            .RunAsync(input, arguments, ("SSH_AUTH_SOCK", Path.Combine(_folder.FullName, "no-agent")));

    private string Describe(string output) => $"seed {Convert.ToHexStringLower(_seed)}: {output}";

    private static string Armour(string label, byte[] blob) => PemEncoding.WriteString(label, blob) + "\n";

    // An SSH string: its length in four bytes, the highest first, and its bytes.
    private static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    private static byte[] Text(string value) => Field(Encoding.ASCII.GetBytes(value));

    private static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
