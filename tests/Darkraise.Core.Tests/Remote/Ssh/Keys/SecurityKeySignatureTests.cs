using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// What SshPublicKey.Verify makes of the signatures of security keys (PROTOCOL.u2f of OpenSSH). SshPublicKeySignatureTests has the
// two key types in its table too; here is what no other type has: the application, the flags and the counter.
public sealed class SecurityKeySignatureTests : IDisposable
{
    private static readonly byte[] Application = [.. "ssh:"u8];
    private static readonly byte[] Data = [.. "what a host or an authority signs"u8];

    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() => _ecdsa.Dispose();

    // The keys and signatures of OpenSSH's own tests, in the format of its PROTOCOL.sshsig.
    [Fact]
    public void The_signatures_that_openssh_recorded_hold()
    {
        byte[] purpose = Recorded("namespace");
        byte[] signed = SshPublicKeySignatureTests.SignedFile(Encoding.ASCII.GetString(purpose), Recorded("signed-data"));
        (string Name, SshSignatureAlgorithm Algorithm)[] rows =
        [
            ("ed25519_sk", SshSignatureAlgorithm.SecurityKeyEd25519),
            ("ecdsa_sk", SshSignatureAlgorithm.SecurityKeyEcdsaNistP256),
        ];
        foreach ((string name, SshSignatureAlgorithm algorithm) in rows)
        {
            SshPublicKey key = SshPublicKey.Parse(Encoding.ASCII.GetString(Recorded(name + ".pub")));
            string armored = Encoding.ASCII.GetString(Recorded(name + ".sig"));
            string base64 = string.Concat(armored.Split('\n').Where(line => !line.StartsWith('-')));
            ReadOnlySpan<byte> file = Convert.FromBase64String(base64);
            Assert.True(file.StartsWith("SSHSIG\0\0\0\u0001"u8), name);
            file = file["SSHSIG\0\0\0\u0001".Length..];
            byte[] signer = Take(ref file);
            Assert.Equal(purpose, Take(ref file));
            Assert.Empty(Take(ref file));
            Assert.Equal("sha512"u8, Take(ref file));
            byte[] signature = Take(ref file);
            Assert.Equal(0, file.Length);

            Assert.Equal(key.Blob.ToArray(), signer);
            Assert.True(key.Verify(algorithm, signed, signature), name);
            Assert.False(key.Verify(algorithm, [.. signed, 0], signature), name);

            // One touch, and the counter of the device in software that made them.
            Assert.Equal((name, "0112345678"), (name, Convert.ToHexString(signature[^5..])));
        }
    }

    [Fact]
    public void Every_byte_of_a_signature_counts()
    {
        List<string> held = [];
        foreach (Device device in Devices())
        {
            SshPublicKey key = device.KeyFor(Application);
            byte[] signature = device.Sign(Application, 1, 7, Data);
            Assert.True(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));
            for (int i = 0; i < signature.Length; i++)
            {
                if (key.Verify(device.Algorithm, Data, signature.AsSpan(0, i)))
                {
                    held.Add($"{device.Name} cut after {i} bytes");
                }

                signature[i] ^= 1;
                if (key.Verify(device.Algorithm, Data, signature))
                {
                    held.Add($"{device.Name} with byte {i} altered");
                }

                signature[i] ^= 1;
            }
        }

        Assert.True(held.Count == 0, string.Join(Environment.NewLine, held));
    }

    // Without the application, a signature that the device made for a web site could pass for one that it made for SSH.
    [Fact]
    public void A_signature_holds_for_its_application_data_and_key_alone()
    {
        Device[] devices = Devices();
        foreach (Device device in devices)
        {
            SshPublicKey key = device.KeyFor(Application);
            byte[] signature = device.Sign(Application, 1, 7, Data);
            Assert.True(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));
            Assert.False(key.Verify(device.Algorithm, [], signature), device.Name);
            Assert.False(key.Verify(device.Algorithm, Data.AsSpan(1), signature), device.Name);
            Assert.False(key.Verify(device.Algorithm, SHA256.HashData(Data), signature), device.Name);

            byte[][] applications =
            [
                [],
                [.. "ssh"u8],
                [.. Application, 0],
                [.. "ssh:work"u8],
                [.. "https://example.org"u8],
            ];
            foreach (byte[] application in applications)
            {
                SshPublicKey other = device.KeyFor(application);
                Assert.False(
                    other.Verify(device.Algorithm, Data, signature),
                    $"{device.Name} for {Convert.ToHexString(application)}"
                );
                Assert.NotEqual(key, other);
                Assert.NotEqual(key.Fingerprint, other.Fingerprint);
            }

            Assert.All(
                devices.Where(other => other != device),
                other => Assert.False(other.KeyFor(Application).Verify(other.Algorithm, Data, signature), device.Name)
            );
        }
    }

    // Any bytes make an application. PROTOCOL.u2f has it start with "ssh:" and leaves the rest to who makes the key.
    [Fact]
    public void An_application_is_kept_as_its_bytes()
    {
        byte[][] applications =
        [
            [],
            [0],
            [.. Application, 0, 1],
            [0xFF, 0xFE, 0x80],
            [.. "ssh:\u00fc"u8],
            new byte[4096],
        ];
        foreach (Device device in Devices())
        {
            foreach (byte[] application in applications)
            {
                SshPublicKey key = device.KeyFor(application);
                Assert.Equal((true, 256, device.Name), (key.IsSupported, key.KeySize, key.KeyType));
                Assert.Equal(KeyWire.Field(application), key.Blob.ToArray()[^(4 + application.Length)..]);

                byte[] signature = device.Sign(application, 1, 7, Data);
                Assert.True(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));
            }
        }
    }

    // A signature without a touch (flags 0) and a counter that has gone back hold as in OpenSSH, because nobody here judges
    // them. They are signed all the same: nobody on the way turns the one into a signature with a touch.
    [Fact]
    public void Flags_and_counter_are_signed_and_judged_by_nobody()
    {
        byte[] flags = [0, 1, 4, 5, 0x80, 0xFF];
        uint[] counters = [0, 7, uint.MaxValue];
        foreach (Device device in Devices())
        {
            SshPublicKey key = device.KeyFor(Application);
            foreach (byte flag in flags)
            {
                foreach (uint counter in counters)
                {
                    byte[] signature = device.Sign(Application, flag, counter, Data);
                    Assert.Equal(flag, signature[^5]);
                    Assert.Equal(counter, BinaryPrimitives.ReadUInt32BigEndian(signature.AsSpan(signature.Length - 4)));
                    Assert.True(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));

                    signature[^5] ^= 1;
                    Assert.False(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));
                }
            }
        }
    }

    [Fact]
    public void A_signature_of_another_form_is_refused()
    {
        byte[] trailer = Device.Trailer(1, 7);
        foreach (Device device in Devices())
        {
            SshPublicKey key = device.KeyFor(Application);
            byte[] name = KeyWire.Text(device.Name);
            byte[] value = device.SignBytes(Device.Message(Application, trailer, Data));
            byte[] overData = device.SignBytes(Data);
            Assert.True(key.Verify(device.Algorithm, Data, [.. name, .. KeyWire.Field(value), .. trailer]), key.ToString());

            (string Name, byte[] Signature)[] rows =
            [
                ("nothing", []),
                ("a name alone", name),
                ("flags and counter alone", [.. name, .. trailer]),
                ("an empty signature", [.. name, .. KeyWire.Field([]), .. trailer]),
                ("no flags and counter", [.. name, .. KeyWire.Field(value)]),
                ("no counter", [.. name, .. KeyWire.Field(value), 1]),
                ("a counter of three bytes", [.. name, .. KeyWire.Field(value), .. trailer[..4]]),
                ("a counter of five bytes", [.. name, .. KeyWire.Field(value), .. trailer, 0]),
                ("a byte before the flags", [.. name, .. KeyWire.Field(value), 0, .. trailer]),
                ("flags and counter in the string", [.. name, .. KeyWire.Field([.. value, .. trailer])]),
                ("flags and counter twice", [.. name, .. KeyWire.Field([.. value, .. trailer]), .. trailer]),
                ("flags and counter in front", [.. name, .. trailer, .. KeyWire.Field(value)]),
                ("no string around the signature", [.. name, .. value, .. trailer]),
                ("a signature of the data itself", [.. name, .. KeyWire.Field(overData), .. trailer]),
                ("the same as any other key writes it", [.. name, .. KeyWire.Field(overData)]),
                ("the plain key's name", [.. KeyWire.Text(device.PlainName), .. KeyWire.Field(value), .. trailer]),
                ("the plain key's signature", [.. KeyWire.Text(device.PlainName), .. KeyWire.Field(overData)]),
                (
                    "the name of a web browser's signature",
                    [.. KeyWire.Text("webauthn-sk-ecdsa-sha2-nistp256@openssh.com"), .. KeyWire.Field(value), .. trailer]
                ),
            ];
            Assert.All(
                rows,
                row => Assert.False(key.Verify(device.Algorithm, Data, row.Signature), $"{device.Name}: {row.Name}")
            );
        }
    }

    // The key in the device is one that could stand alone. As such it makes other signatures, and neither kind passes for the
    // other.
    [Fact]
    public void The_plain_key_with_the_same_numbers_is_another_key()
    {
        foreach (Device device in Devices())
        {
            SshPublicKey key = device.KeyFor(Application);
            SshPublicKey plain = SshPublicKey.FromBlob([.. KeyWire.Text(device.PlainName), .. device.Fields]);
            SshSignatureAlgorithm plainAlgorithm = plain.SignatureAlgorithms.Single();
            byte[] plainSignature = [.. KeyWire.Text(device.PlainName), .. KeyWire.Field(device.SignBytes(Data))];
            Assert.NotEqual(key, plain);
            Assert.True(plain.Verify(plainAlgorithm, Data, plainSignature), Describe(plain, plainSignature));

            byte[] signature = device.Sign(Application, 1, 7, Data);
            byte[] renamed = [.. KeyWire.Text(device.PlainName), .. signature[(4 + device.Name.Length)..]];
            Assert.False(plain.Verify(plainAlgorithm, Data, signature), device.Name);
            Assert.False(plain.Verify(plainAlgorithm, Data, renamed), device.Name);
            Assert.False(plain.Verify(plainAlgorithm, Data, renamed.AsSpan(..^5)), device.Name);
            Assert.False(plain.Verify(device.Algorithm, Data, signature), device.Name);
            Assert.False(key.Verify(plainAlgorithm, Data, plainSignature), device.Name);
        }
    }

    // As with a plain ECDSA key, the platform says no when the point is used, in its own way.
    [Fact]
    public void A_point_that_is_not_on_the_curve_loads_and_verifies_nothing()
    {
        Device device = Devices()[1];
        byte[] signature = device.Sign(Application, 1, 7, Data);
        byte[] fields = [.. device.Fields[..^1], (byte)(device.Fields[^1] ^ 1)];
        SshPublicKey key = SshPublicKey.FromBlob([.. KeyWire.Text(device.Name), .. fields, .. KeyWire.Field(Application)]);

        Assert.True(key.IsSupported);
        Assert.False(key.Verify(device.Algorithm, Data, signature), Describe(key, signature));
        Assert.False(key.Verify(device.Algorithm, Data, signature), "once more: " + Describe(key, signature));
    }

    private static string Describe(SshPublicKey key, byte[] signature) => $"{key} and {Convert.ToHexString(signature)}";

    // A file of the extract, whose README says where it comes from.
    private static byte[] Recorded(string name)
    {
        using JsonDocument extract = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/remote-vectors/security-keys.json"))
        );
        JsonElement file = extract
            .RootElement.GetProperty("files")
            .EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == name);
        return file.GetProperty("content").GetBytesFromBase64();
    }

    // Takes an SSH string off the front.
    private static byte[] Take(ref ReadOnlySpan<byte> rest)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(rest);
        byte[] value = rest.Slice(4, length).ToArray();
        rest = rest[(4 + length)..];
        return value;
    }

    // One of each kind, the Ed25519 one first.
    private Device[] Devices()
    {
        byte[] seed = [.. Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i)];
        byte[] publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.PublicKey(seed, publicKey);
        ECPoint point = _ecdsa.ExportParameters(includePrivateParameters: false).Q;
        return
        [
            new Device(
                SshSignatureAlgorithm.SecurityKeyEd25519,
                "sk-ssh-ed25519@openssh.com",
                "ssh-ed25519",
                KeyWire.Field(publicKey),
                data =>
                {
                    byte[] signature = new byte[Ed25519.SignatureSize];
                    Ed25519.Sign(seed, publicKey, data, signature);
                    return signature;
                }
            ),
            new Device(
                SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
                "sk-ecdsa-sha2-nistp256@openssh.com",
                "ecdsa-sha2-nistp256",
                [.. KeyWire.Text("nistp256"), .. KeyWire.Field([4, .. point.X!, .. point.Y!])],
                data =>
                {
                    byte[] signature = _ecdsa.SignData(data, HashAlgorithmName.SHA256);
                    return [.. Number(signature.AsSpan(0, 32)), .. Number(signature.AsSpan(32))];
                }
            ),
        ];

        static byte[] Number(ReadOnlySpan<byte> value) =>
            KeyWire.Mpint(new BigInteger(value, isUnsigned: true, isBigEndian: true));
    }

    // A security key without the device. It signs by the text of PROTOCOL.u2f and shares no code with the module. `Fields` are
    // those of the plain key, and `SignBytes` makes what stands in the string of a plain key's signature.
    private sealed record Device(
        SshSignatureAlgorithm Algorithm,
        string Name,
        string PlainName,
        byte[] Fields,
        Func<byte[], byte[]> SignBytes
    )
    {
        // The flags and the counter, as they are signed and as they are sent.
        public static byte[] Trailer(byte flags, uint counter)
        {
            byte[] trailer = new byte[5];
            trailer[0] = flags;
            BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(1), counter);
            return trailer;
        }

        // What the device signs in place of the data.
        public static byte[] Message(byte[] application, byte[] trailer, byte[] data) =>
            [.. SHA256.HashData(application), .. trailer, .. SHA256.HashData(data)];

        public SshPublicKey KeyFor(byte[] application) =>
            SshPublicKey.FromBlob([.. KeyWire.Text(Name), .. Fields, .. KeyWire.Field(application)]);

        public byte[] Sign(byte[] application, byte flags, uint counter, byte[] data)
        {
            byte[] trailer = Trailer(flags, counter);
            return [.. KeyWire.Text(Name), .. KeyWire.Field(SignBytes(Message(application, trailer, data))), .. trailer];
        }
    }
}
