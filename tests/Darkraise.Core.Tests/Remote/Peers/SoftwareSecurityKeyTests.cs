using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Peers;

// Its keys and signatures are those of OpenSSH's PROTOCOL.u2f. The expected values come from Python's cryptography.
public sealed class SoftwareSecurityKeyTests : IDisposable
{
    private const string Ed25519Line =
        "sk-ssh-ed25519@openssh.com AAAAGnNrLXNzaC1lZDI1NTE5QG9wZW5zc2guY29tAAAAIO5k2c3R9MIgA6tUk5hCjtwz5Ds2KNSXhvgsFzBtxUnb"
        + "AAAABHNzaDo=";

    private const string EcdsaLine =
        "sk-ecdsa-sha2-nistp256@openssh.com AAAAInNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20AAAAIbmlzdHAyNTYAAABBBBZ+bJUQ"
        + "YzxPlJ1P62ADP+FnnQmxofcDlwAK7KnFnqmfUoTWleWOTd0hCAGKxkJIvkc0vM406ry3bJHOnCmMxVgAAAAEc3NoOg==";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dr-sk-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Each_algorithm_has_its_key_in_every_run()
    {
        Assert.Equal(Ed25519Line, SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519).PublicKey.ToString());
        Assert.Equal(EcdsaLine, SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256).PublicKey.ToString());
    }

    // The application is the last field of the public key.
    [Fact]
    public void Another_application_makes_another_key()
    {
        SshPublicKey first = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519).PublicKey;
        SshPublicKey other = SoftwareSecurityKey
            .Create(SshSignatureAlgorithm.SecurityKeyEd25519, application: "ssh:other")
            .PublicKey;

        Assert.NotEqual(first, other);
        Assert.Equal((byte[])[.. first.Blob[..^8].Span, 0, 0, 0, 9, .. "ssh:other"u8], other.Blob.ToArray());
    }

    // Name, signature, flags and counter. The device signs the hash of the application, the two values and the hash of the data.
    [Fact]
    public void An_ed25519_key_signs_as_a_device_does()
    {
        SshPrivateKey touched = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
        SshPrivateKey verified = SoftwareSecurityKey.Create(
            SshSignatureAlgorithm.SecurityKeyEd25519,
            flags: 5,
            counter: 0x01020304,
            application: "ssh:other"
        );
        const string name = "0000001a736b2d7373682d65643235353139406f70656e7373682e636f6d";

        Assert.Equal(
            name
                + "000000408b98bb19e02abc8cbfe83f323dc1cf45cbb3002d1b11132390757e37e3e4bf01718794941c7d6c0dcdce527d7f5ad5c24b"
                + "5759e1bdddccc9a68baee26eb65e050100000007",
            Convert.ToHexStringLower(touched.Sign(SshSignatureAlgorithm.SecurityKeyEd25519, "data"u8))
        );
        Assert.Equal(
            name
                + "000000406155f9c780840f7e7592afdb1e6864cf84c0606606ac1d58f1375a4cdeba448ec3346d9ce861066044844f60d5226402e2"
                + "1c5c39b4ee89e68ce0055fd31f7e080501020304",
            Convert.ToHexStringLower(verified.Sign(SshSignatureAlgorithm.SecurityKeyEd25519, "data"u8))
        );
    }

    // ECDSA signs differently each time, so .NET judges the signature.
    [Fact]
    public void An_ecdsa_key_signs_as_a_device_does()
    {
        SshPrivateKey key = SoftwareSecurityKey.Create(
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            flags: 4,
            counter: uint.MaxValue
        );

        var blob = new WireReader(key.Sign(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "data"u8), "The signature");

        Assert.Equal("sk-ecdsa-sha2-nistp256@openssh.com", blob.ReadText());
        var numbers = new WireReader(blob.ReadString(), "The two numbers");
        byte[] signature = [.. Padded(numbers.ReadUnsignedMpint()), .. Padded(numbers.ReadUnsignedMpint())];
        numbers.ExpectEnd();
        Assert.Equal((byte)4, blob.ReadByte());
        Assert.Equal(uint.MaxValue, blob.ReadUInt32());
        blob.ExpectEnd();
        byte[] signed = [.. SHA256.HashData("ssh:"u8), 4, 255, 255, 255, 255, .. SHA256.HashData("data"u8)];
        using ECDsa pair = PairOf(key.PublicKey);
        Assert.True(pair.VerifyData(signed, signature, HashAlgorithmName.SHA256));
    }

    [Fact]
    public void Its_public_half_verifies_what_it_signs()
    {
        SshSignatureAlgorithm[] algorithms =
        [
            SshSignatureAlgorithm.SecurityKeyEd25519,
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
        ];
        foreach (SshSignatureAlgorithm algorithm in algorithms)
        {
            SshPrivateKey key = SoftwareSecurityKey.Create(algorithm);
            byte[] signature = key.Sign(algorithm, "data"u8);

            Assert.Equal([algorithm], key.PublicKey.SignatureAlgorithms);
            Assert.True(key.PublicKey.Verify(algorithm, "data"u8, signature));
            Assert.False(key.PublicKey.Verify(algorithm, "date"u8, signature));
            Assert.False(key.PublicKey.Verify(algorithm, "data"u8, [.. signature[..^1], 8]));
        }
    }

    [Fact]
    public void A_plain_algorithm_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SoftwareSecurityKey.Create(SshSignatureAlgorithm.Ed25519));
        Assert.Throws<ArgumentOutOfRangeException>(() => SoftwareSecurityKey.Create(SshSignatureAlgorithm.EcdsaNistP256));
    }

    // One run for each algorithm, over a signed file as OpenSSH's PROTOCOL.sshsig has it.
    [Theory(Timeout = 120_000)]
    [InlineData("sk-ssh-ed25519@openssh.com")]
    [InlineData("sk-ecdsa-sha2-nistp256@openssh.com")]
    public async Task Ssh_keygen_accepts_its_signature(string name)
    {
        LimitedProgram keygen = LimitedProgram.Require("ssh-keygen");
        Assert.True(SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm));
        SshPrivateKey key = SoftwareSecurityKey.Create(algorithm);
        byte[] data = [.. "signed \0 data\n"u8, 0xff];
        string signers = Path.Combine(_folder.FullName, "signers");
        string signature = Path.Combine(_folder.FullName, "signature");
        await File.WriteAllTextAsync(signers, $"tester {key.PublicKey}\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(signature, SignedFile(key, algorithm, data), TestContext.Current.CancellationToken);

        LimitedProgramResult verified = await keygen.RunAsync(
            data,
            ["-Y", "verify", "-f", signers, "-I", "tester", "-n", "file", "-s", signature]
        );

        Assert.True(verified.ExitCode == 0, verified.Text);
        Assert.Contains(key.PublicKey.Fingerprint, verified.Text, StringComparison.Ordinal);
    }

    // The signature is over the namespace "file", the hash of the file and what stands in front of both.
    private static string SignedFile(SshPrivateKey key, SshSignatureAlgorithm algorithm, byte[] data)
    {
        using var signed = new WireBuffer();
        signed.WriteBytes("SSHSIG"u8);
        WriteTerms(signed);
        signed.WriteString(SHA512.HashData(data));

        using var file = new WireBuffer();
        file.WriteBytes("SSHSIG"u8);
        file.WriteUInt32(1);
        file.WriteString(key.PublicKey.Blob.Span);
        WriteTerms(file);
        file.WriteString(key.Sign(algorithm, signed.Span));
        var lines = new StringBuilder("-----BEGIN SSH SIGNATURE-----\n");
        foreach (char[] line in Convert.ToBase64String(file.Span).Chunk(70))
        {
            lines.Append(line).Append('\n');
        }

        return lines.Append("-----END SSH SIGNATURE-----\n").ToString();

        // The namespace, a field that is reserved, and the name of the hash.
        static void WriteTerms(WireBuffer buffer)
        {
            buffer.WriteText("file");
            buffer.WriteText("");
            buffer.WriteText("sha512");
        }
    }

    private static ECDsa PairOf(SshPublicKey key)
    {
        var fields = new WireReader(key.Blob.Span, "The public key");
        _ = fields.ReadText();
        Assert.Equal("nistp256", fields.ReadText());
        byte[] point = fields.ReadString().ToArray();
        return ECDsa.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..] },
            }
        );
    }

    // To the 32 bytes that .NET takes.
    private static byte[] Padded(ReadOnlySpan<byte> number)
    {
        byte[] padded = new byte[32];
        number.CopyTo(padded.AsSpan(padded.Length - number.Length));
        return padded;
    }
}
