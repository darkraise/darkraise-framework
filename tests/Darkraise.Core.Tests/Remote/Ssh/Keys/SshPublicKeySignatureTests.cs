using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// What SshPublicKey.Verify takes and refuses. The signatures are OpenSSH's, the platform's and the Ed25519 kernel's; those with
// an unusual form were computed with the private halves of the same keys and checked with OpenSSL, and those of the two security
// keys, which no device made, with `ssh-keygen -Y verify`.
public sealed class SshPublicKeySignatureTests
{
    private static readonly SshSignatureAlgorithm[] Algorithms = Enum.GetValues<SshSignatureAlgorithm>();

    private sealed record Sample(string Name, OpenSshKey Key, SshSignatureAlgorithm Algorithm, byte[] Data, byte[] Signature)
    {
        public SshPublicKey PublicKey { get; } = SshPublicKey.FromBlob(Key.Blob);

        public bool Holds(byte[] signature) => PublicKey.Verify(Algorithm, Data, signature);
    }

    // `ssh-keygen -Y sign -n test@darkraise.invalid` made the first five. The one of the short RSA key is the signature that an
    // authority put under a host certificate with `ssh-keygen -s`: it covers the certificate up to its own length. The last two are
    // over the same file as the first five.
    private static Sample[] Samples()
    {
        byte[] file = SignedFile("test@darkraise.invalid", "a message of the key test\n"u8);
        byte[] certificate = Convert.FromBase64String(
            "AAAAIHNzaC1lZDI1NTE5LWNlcnQtdjAxQG9wZW5zc2guY29tAAAAIBXh8TnWKz1tcEF+WnrcpPhkL+1wv6SIP3htKA0j4FxmAAAA"
                + "IG68KhVTJQsjTbxzE6pXYudokwwhLuYY3+6m22r4du5KAAAAAAAAAAAAAAACAAAAEHRlc3QtY2VydGlmaWNhdGUAAAAQAAAADGhv"
                + "c3QuaW52YWxpZAAAAAAAAAAA//////////8AAAAAAAAAAAAAAAAAAACXAAAAB3NzaC1yc2EAAAADAQABAAAAgQCoj6qM1mp6jnp2"
                + "N4y2Hzpo0ynZbJtsrbw9Obt1pddU0n2y8vjoZDN8WNRPtbL447vTDRI+Wya7wSFBlhQtEUNhSwaQr5BRxhRbWiqUYAurooH7oIOy"
                + "DHc9L00/cOASPUzmvYE9fn4eUl/fxbdbsjtcZw1BYYiht8KguNVDfjLUHwAAAJQAAAAMcnNhLXNoYTItMjU2AAAAgE15z/mtC4db"
                + "oBaH827JX3S/Jc5G4I2352gnPEhhFtLPU7TVYcpcGyggO60xGeoScL7NNb8RsF+DE+woOLBNr/fKgHqID4qN+mAHAlmmztl3E+rp"
                + "7OZhSh+uuZ8PX9rS2eSczBj1uQGPRIcz3vk4mr+o0KyMir0o8CjiL3pseZyu"
        );
        Sample OfFile(string name, OpenSshKey key, SshSignatureAlgorithm algorithm, string signature) =>
            new(name, key, algorithm, file, Convert.FromBase64String(signature));
        return
        [
            OfFile(
                "ed25519",
                OpenSshKey.Ed25519,
                SshSignatureAlgorithm.Ed25519,
                "AAAAC3NzaC1lZDI1NTE5AAAAQM+Wqi3517OE7uSMvGRuI+aaojKIvXwKIgUpkVWaA78aLJ6tTwF9Uc8rSjN/CNilx52adiGWPNqD"
                    + "NzwcqY17dgo="
            ),
            OfFile(
                "p256",
                OpenSshKey.P256,
                SshSignatureAlgorithm.EcdsaNistP256,
                "AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAABJAAAAIAOVGslwtHvDlNlbFHz5EDx3TY7+5Ga4erzaDnJkOj2hAAAAIQCcxhsk9bZF"
                    + "/AQWNTrD/l14y4BcmuxTxwmRX0McnCRQjA=="
            ),
            OfFile(
                "p384",
                OpenSshKey.P384,
                SshSignatureAlgorithm.EcdsaNistP384,
                "AAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAABpAAAAMQCF4UJfJ6iuM1qDaNAW6m+JtOgs8PfrylrfzgCH8/4lH14hF9UEl1hKA/xM"
                    + "kAJVvz4AAAAwJTsaL7yTFl6iIuJbBo1+/iPoohxvlYN7xmSxXr38UpGUJ7AaqT5kD6Q/UHKlorED"
            ),
            OfFile(
                "p521",
                OpenSshKey.P521,
                SshSignatureAlgorithm.EcdsaNistP521,
                "AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAACMAAAAQgGpH+BbW9dKhn5Hm1izuHdaZJyzQcEFq5OQ+dDnmT9j6hhEGsnATkIB3l0X"
                    + "7BZr4538R9QN4MxnydK8GymKEeWYigAAAEIB5H3QvVjIyJcAcj0igfZTydD0JLUhBH5Flk9xNAbH3d/KlHWO6EHcHMNEydVnPMH3"
                    + "dQTj074pFQ/neUMSwmM7vSI="
            ),
            OfFile(
                "rsa, sha-512",
                OpenSshKey.Rsa,
                SshSignatureAlgorithm.RsaSha512,
                "AAAADHJzYS1zaGEyLTUxMgAAAQB5KYYKCcZ139BtZrxWJMhCuDcpimepA+i7YhQmsjNyblWCfqN3u5Tn1XoMYTncvczvh7QB9DlJ"
                    + "EBFINuWYLl+iMtmMT92wo+7cypsndjWkuAVBCTEP87YHHXWhEP8S1WzWkzM+/7hXi+CF0bfRhqqgkFL5bCDHEnpdZYRkI4HsOfmb"
                    + "45QF5o9s2tKmTvPUwmCyYUbm9dPv6jgM2qnVGfaeMkoWCrotmg7W/r/UHEI+JpQnickr5NAuU+b77A7ON7aYG+GxgZlxAtR/AwDj"
                    + "t6gaRIVaahns9U8z1oY5KzSUgqVGlgk72x+yZrfPbF4HWSGc0S7OBtXd0rYX9dOVD2+R"
            ),
            new("rsa, sha-256", OpenSshKey.SmallRsa, SshSignatureAlgorithm.RsaSha256, certificate[..^152], certificate[^148..]),
            OfFile(
                "sk-ed25519",
                OpenSshKey.SecurityKeyEd25519,
                SshSignatureAlgorithm.SecurityKeyEd25519,
                "AAAAGnNrLXNzaC1lZDI1NTE5QG9wZW5zc2guY29tAAAAQC3Lb34S4M3nEtKWRduSaYf7LZszfFzTgSaV1tamEBCiJH91RuqZXTwG/fRm"
                    + "HRCEaA2PvXPvYAQW2X5bT6CLYwoBAQIDBA=="
            ),
            OfFile(
                "sk-p256",
                OpenSshKey.SecurityKeyP256,
                SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
                "AAAAInNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20AAABJAAAAIDLkhHXDZBnpeogcVwHwjSNuhTOnCYVuSBIabZuhCWdC"
                    + "AAAAIQDDqJ0cC/3Lb6hkPurJAV46eUXMVu9ydWec5ELMPSlUkgEBAgME"
            ),
        ];
    }

    [Fact]
    public void Signatures_of_openssh_hold()
    {
        Assert.All(Samples(), sample => Assert.True(sample.Holds(sample.Signature), sample.Name));
    }

    [Fact]
    public void A_signature_holds_for_its_data_key_and_algorithm_alone()
    {
        Sample[] samples = Samples();
        foreach (Sample sample in samples)
        {
            foreach (SshSignatureAlgorithm algorithm in Algorithms.Where(algorithm => algorithm != sample.Algorithm))
            {
                Assert.False(
                    sample.PublicKey.Verify(algorithm, sample.Data, sample.Signature),
                    $"{sample.Name} asked about {algorithm}"
                );
            }

            foreach (Sample other in samples.Where(other => other != sample))
            {
                Assert.False(
                    other.PublicKey.Verify(sample.Algorithm, sample.Data, sample.Signature),
                    $"{sample.Name} under the key of {other.Name}"
                );
            }

            Assert.False(sample.PublicKey.Verify(sample.Algorithm, sample.Data.AsSpan(1), sample.Signature), sample.Name);
            Assert.False(sample.PublicKey.Verify(sample.Algorithm, [.. sample.Data, 0], sample.Signature), sample.Name);
            Assert.False(sample.PublicKey.Verify(sample.Algorithm, [], sample.Signature), sample.Name);
        }
    }

    [Fact]
    public void A_signature_that_is_cut_altered_or_goes_on_is_refused()
    {
        // The lengths and the name stand in the first bytes. Behind them, where a byte of a number is like the next, every fifth
        // and the last one will do.
        const int Head = 40;
        List<string> held = [];
        foreach (Sample sample in Samples())
        {
            byte[] signature = sample.Signature;
            for (int i = 0; i < signature.Length; i++)
            {
                if (i >= Head && i % 5 != 0 && i != signature.Length - 1)
                {
                    continue;
                }

                if (sample.Holds(signature[..i]))
                {
                    held.Add($"{sample.Name} cut after {i} bytes");
                }

                signature[i] ^= 1;
                if (sample.Holds(signature))
                {
                    held.Add($"{sample.Name} with byte {i} altered");
                }

                signature[i] ^= 1;
            }

            if (sample.Holds([.. signature, 0]))
            {
                held.Add($"{sample.Name} with a byte behind it");
            }
        }

        Assert.True(held.Count == 0, string.Join(Environment.NewLine, held));
    }

    // The name counts even where the number is the right one for the hash that was asked for: a server that agreed on
    // rsa-sha2-512 does not get away with ssh-rsa, which stands for SHA-1.
    [Fact]
    public void The_name_in_a_signature_has_to_be_the_one_that_was_asked_for()
    {
        foreach (Sample sample in Samples())
        {
            string name = SshSignatureAlgorithms.NameOf(sample.Algorithm);
            byte[] body = sample.Signature[(4 + name.Length)..];
            Assert.True(sample.Holds([.. KeyWire.Text(name), .. body]), sample.Name);

            string[] others =
            [
                "",
                "ssh-rsa",
                "ssh-dss",
                name.ToUpperInvariant(),
                name + "\0",
                name + ",",
                name[..^1],
                name + "-cert-v01@openssh.com",
                .. Algorithms.Where(algorithm => algorithm != sample.Algorithm).Select(SshSignatureAlgorithms.NameOf),
            ];
            Assert.All(
                others,
                other => Assert.False(sample.Holds([.. KeyWire.Text(other), .. body]), $"{sample.Name} as {other}")
            );
        }
    }

    // Numbers shorter than the curve's, numbers with the byte that keeps them from being negative, and one of each kind.
    [Fact]
    public void Ecdsa_numbers_of_any_length_are_read()
    {
        (OpenSshKey Key, SshSignatureAlgorithm Algorithm, string Data, string Signature)[] rows =
        [
            (
                OpenSshKey.P256,
                SshSignatureAlgorithm.EcdsaNistP256,
                "message 65",
                "AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAABGAAAAH2WaqChxPywzOFumXaSZ6UF+ygLe7qCyPod586Kk3vcAAAAfYrHROGBH4ilf"
                    + "oytOIa71tUCtY+3tYRWQ3jD0J/ZrAA=="
            ),
            (
                OpenSshKey.P256,
                SshSignatureAlgorithm.EcdsaNistP256,
                "message 3",
                "AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAABKAAAAIQDM96h75coW6sAIkj2rHii4EjEFqjzNmRhwUiLKXTp8xgAAACEAunb5IfrW"
                    + "PUva9L4bgD896V+X7XtyqDijJhJtNW68anI="
            ),
            (
                OpenSshKey.P384,
                SshSignatureAlgorithm.EcdsaNistP384,
                "message 1",
                "AAAAE2VjZHNhLXNoYTItbmlzdHAzODQAAABoAAAALwmfWelECKLMHy80JcnQ2A4yS5pfrOb2xUFe3RQ/wZOUnMEcJ1TYvdIOVttn"
                    + "TJmaAAAAMQD2SCfX/J7FP8G65Bt1TPmcGXDuvb0kaBFiJQXu6KhawByUskQvtatHYDFDtMaXUC4="
            ),
            (
                OpenSshKey.P521,
                SshSignatureAlgorithm.EcdsaNistP521,
                "message 339",
                "AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAACJAAAAQExtwri8DKAVDVqtl6gtGVxYnWdeRFt2PTsjWTrZOPPrP1ygqixqaauiNegc"
                    + "vEThjDoFtlEZWmOClGNwWwyuwJ4AAABBAOf8ODaSDV41pLix71Kv1Mw6emh+LiHjObqAFeiU2xbTkO98ZLJ1jRIsxpFW8Oc/b1Ui"
                    + "Gc0aXMPNfReEF9tv81I="
            ),
        ];
        foreach ((OpenSshKey sample, SshSignatureAlgorithm algorithm, string data, string signature) in rows)
        {
            SshPublicKey key = SshPublicKey.FromBlob(sample.Blob);
            byte[] signed = Encoding.ASCII.GetBytes(data);
            byte[] blob = Convert.FromBase64String(signature);
            Assert.True(key.Verify(algorithm, signed, blob), data);

            // A needless zero byte is passed over here, as OpenSSH does: nobody finds or compares a key by its signatures.
            string name = SshSignatureAlgorithms.NameOf(algorithm);
            (byte[] r, byte[] s) = Numbers(blob, name);
            Assert.True(key.Verify(algorithm, signed, Ecdsa(name, [0, .. r], [0, 0, .. s])), data);
        }
    }

    [Fact]
    public void Ecdsa_numbers_that_no_signature_has_are_refused()
    {
        Sample sample = Samples()[1];
        string name = SshSignatureAlgorithms.NameOf(sample.Algorithm);
        (byte[] r, byte[] s) = Numbers(sample.Signature, name);
        BigInteger order = BigInteger.Parse(
            "0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551",
            NumberStyles.HexNumber,
            CultureInfo.InvariantCulture
        );
        BigInteger ValueOf(byte[] number) => new(number, isUnsigned: true, isBigEndian: true);
        byte[] BytesOf(BigInteger value) => value.ToByteArray(isBigEndian: true);
        Assert.True(sample.Holds(Ecdsa(name, r, s)));

        (string Name, byte[] Signature)[] rows =
        [
            ("both 0", Ecdsa(name, [], [])),
            ("r is 0", Ecdsa(name, [], s)),
            ("s is 0", Ecdsa(name, r, [])),
            ("the order added to r", Ecdsa(name, BytesOf(ValueOf(r) + order), s)),
            ("the order added to s", Ecdsa(name, r, BytesOf(ValueOf(s) + order))),
            ("s is the order", Ecdsa(name, r, BytesOf(order))),
            ("r is longer than the curve", Ecdsa(name, [1, .. new byte[32]], s)),
            ("s is much longer", Ecdsa(name, r, [1, .. new byte[4096]])),
            ("r is negative", Ecdsa(name, [0x80, .. r], s)),
            ("s is negative", Ecdsa(name, r, BytesOf(-ValueOf(s)))),
            ("r and s in one", [.. KeyWire.Text(name), .. KeyWire.Field(KeyWire.Field([.. r, .. s]))]),
            ("no numbers", [.. KeyWire.Text(name), .. KeyWire.Field([])]),
            (
                "a third number",
                [.. KeyWire.Text(name), .. KeyWire.Field([.. KeyWire.Field(r), .. KeyWire.Field(s), .. KeyWire.Field([1])])]
            ),
            ("two numbers and no string around them", [.. KeyWire.Text(name), .. KeyWire.Field(r), .. KeyWire.Field(s)]),
        ];
        Assert.All(rows, row => Assert.False(sample.Holds(row.Signature), row.Name));
    }

    // RFC 8332 section 3: some signers leave out the zero bytes in front of the number.
    [Fact]
    public void An_rsa_signature_without_its_first_zero_byte_holds()
    {
        (OpenSshKey Key, SshSignatureAlgorithm Algorithm, string Data, string Signature)[] rows =
        [
            (
                OpenSshKey.Rsa,
                SshSignatureAlgorithm.RsaSha512,
                "message 145",
                "AAAADHJzYS1zaGEyLTUxMgAAAP/ISrWRRRZNOkf8Q5WB6jCty9l/aZiyhvCOryQMpFD0BNtPZUbDdd+8PmkCEufj3e8ZZAK2wefB"
                    + "6LhxzWaB4B6XMXorOKY93CzUagsaPzoFiWsfLzILmcta3dulcTsYj7kaXr1LqHcBKWWNtVZflxO5vH9EcZSPtotcY5BQOsWD/kAh"
                    + "liKlvOhwyXXzKbGVusFTcZYX7YRqJvShG+lp+bXr8jVfdR3/en9TetHUfu96lD3LnKme59HD8gEPnbcYSGyjZ8qkZTrItFPExlBm"
                    + "g+o5kKpGuakhheuQoyo5Ob2CI6N55bXS3xnXed8quaMPE8MZqNGV0Nctx29pU8sGf3Y="
            ),
            (
                OpenSshKey.SmallRsa,
                SshSignatureAlgorithm.RsaSha256,
                "message 70",
                "AAAADHJzYS1zaGEyLTI1NgAAAH9VwEEs/hNSpoI/SCzkYyicdnUDv1Hljwwb3UduSWZqyrhUg5b0W1Zcp3ksUxukbULVFwICGcIN"
                    + "IjlTRZgRgqdliTCoFjd0Hlel9gOjok1dpGz8PA87uY/iCi369lC794f6Kc8bcrOWaFZKXeFfMT8Czy6HG/pzBC8QP4oMndMx"
            ),
        ];
        foreach ((OpenSshKey sample, SshSignatureAlgorithm algorithm, string data, string signature) in rows)
        {
            SshPublicKey key = SshPublicKey.FromBlob(sample.Blob);
            byte[] signed = Encoding.ASCII.GetBytes(data);
            byte[] blob = Convert.FromBase64String(signature);
            string name = SshSignatureAlgorithms.NameOf(algorithm);
            byte[] number = blob[(4 + name.Length + 4)..];
            Assert.Equal((key.KeySize / 8) - 1, number.Length);

            Assert.True(key.Verify(algorithm, signed, blob), name);
            Assert.True(key.Verify(algorithm, signed, [.. KeyWire.Text(name), .. KeyWire.Field([0, .. number])]), name);
            Assert.False(key.Verify(algorithm, signed, [.. KeyWire.Text(name), .. KeyWire.Field([0, 0, .. number])]), name);
            Assert.False(key.Verify(algorithm, signed, [.. KeyWire.Text(name), .. KeyWire.Field([.. number, 0])]), name);
            Assert.False(key.Verify(algorithm, signed, [.. KeyWire.Text(name), .. KeyWire.Field([])]), name);
        }
    }

    // No tool makes such a key: 1,025 bits, and an exponent of 64, the longest that is taken. Every platform has to know it.
    [Fact]
    public void An_rsa_key_of_an_odd_size_with_the_longest_exponent_is_used()
    {
        SshPublicKey key = SshPublicKey.FromBlob(
            Convert.FromBase64String(
                "AAAAB3NzaC1yc2EAAAAJAIAAAAAAAAAdAAAAgQHWIBKVRcHxX+UUAiweglO1NylQKwTscnuLC8yuIx7iyT3G1ypQfXKISOsT8hwI"
                    + "sSLSTLSqOnyuWYi3qLun823blDowobkVZt7Rl78ndyz0uBvfdj/3uFzeYlmpAPWcVXzqimML5RNvRtDGwsQ0A+xyYrjh3ZaWJwJN"
                    + "cRceGxeU/Q=="
            )
        );
        byte[] signature = Convert.FromBase64String(
            "AAAADHJzYS1zaGEyLTUxMgAAAIEAvi78mz0Sn6l6vkxfHsbYw06CzjfroN0x6JmjpTBbe2+ZRRDLD4Ge555hp+44T2eOoF15ZdxA"
                + "1inJYbBZyRmLkq/lwZwZChWMrI3RcC5EPYq4IaqO2KKy9ejvZaHB6cNKL6ubA6kjdT9ct09nIxOWTYTyukTiqO773KIH/qGp/xM="
        );

        Assert.Equal(1025, key.KeySize);
        Assert.True(key.Verify(SshSignatureAlgorithm.RsaSha512, "data"u8, signature));
        Assert.False(key.Verify(SshSignatureAlgorithm.RsaSha512, "date"u8, signature));
    }

    [Fact]
    public void Signatures_of_the_platform_hold()
    {
        byte[] data = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        (SshSignatureAlgorithm Algorithm, string Curve)[] curves =
        [
            (SshSignatureAlgorithm.EcdsaNistP256, "nistp256"),
            (SshSignatureAlgorithm.EcdsaNistP384, "nistp384"),
            (SshSignatureAlgorithm.EcdsaNistP521, "nistp521"),
        ];
        foreach ((SshSignatureAlgorithm algorithm, string name) in curves)
        {
            Assert.True(SshCurve.TryGet(name, out SshCurve? curve), name);
            using ECDsa ecdsa = ECDsa.Create(curve.Curve);
            ECPoint point = ecdsa.ExportParameters(includePrivateParameters: false).Q;
            string type = "ecdsa-sha2-" + name;
            SshPublicKey key = SshPublicKey.FromBlob([
                .. KeyWire.Text(type),
                .. KeyWire.Text(name),
                .. KeyWire.Field([4, .. point.X!, .. point.Y!]),
            ]);

            // The numbers are new each time: half of them need the byte that keeps them from being negative, and a few are
            // short.
            for (int length = 0; length < 8; length++)
            {
                byte[] signature = ecdsa.SignData(data.AsSpan(0, length), curve.Hash);
                byte[] r = signature[..(signature.Length / 2)];
                byte[] s = signature[(signature.Length / 2)..];
                byte[] blob = Ecdsa(type, WithoutZeros(r), WithoutZeros(s));
                string failure = $"{type} {key} over {length} bytes: {Convert.ToHexString(blob)}";
                Assert.True(key.Verify(algorithm, data.AsSpan(0, length), blob), failure);
                Assert.False(key.Verify(algorithm, data.AsSpan(0, length + 1), blob), failure);
            }
        }

        // Large enough for the PSS signature with SHA-512 below, and quicker to make than one of 2,048 bits.
        using RSA rsa = RSA.Create(1536);
        RSAParameters numbers = rsa.ExportParameters(includePrivateParameters: false);
        SshPublicKey rsaKey = SshPublicKey.FromBlob(
            KeyWire.Rsa(
                new BigInteger(numbers.Exponent, isUnsigned: true, isBigEndian: true),
                new BigInteger(numbers.Modulus, isUnsigned: true, isBigEndian: true)
            )
        );
        (SshSignatureAlgorithm Algorithm, string Name, HashAlgorithmName Hash)[] hashes =
        [
            (SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512", HashAlgorithmName.SHA512),
            (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256", HashAlgorithmName.SHA256),
        ];
        foreach ((SshSignatureAlgorithm algorithm, string name, HashAlgorithmName hash) in hashes)
        {
            byte[] signature = rsa.SignData(data, hash, RSASignaturePadding.Pkcs1);
            Assert.True(rsaKey.Verify(algorithm, data, [.. KeyWire.Text(name), .. KeyWire.Field(signature)]), $"{name} {rsaKey}");

            byte[] pss = rsa.SignData(data, hash, RSASignaturePadding.Pss);
            Assert.False(rsaKey.Verify(algorithm, data, [.. KeyWire.Text(name), .. KeyWire.Field(pss)]), $"{name} {rsaKey}");
        }
    }

    [Fact]
    public void Signatures_of_the_ed25519_kernel_hold()
    {
        byte[] seed = [.. Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i)];
        byte[] publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.PublicKey(seed, publicKey);
        SshPublicKey key = SshPublicKey.FromBlob([.. KeyWire.Text("ssh-ed25519"), .. KeyWire.Field(publicKey)]);
        byte[] data = [.. "data"u8];
        byte[] signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(seed, publicKey, data, signature);

        byte[] Blob(byte[] value) => [.. KeyWire.Text("ssh-ed25519"), .. KeyWire.Field(value)];
        Assert.True(key.Verify(SshSignatureAlgorithm.Ed25519, data, Blob(signature)));
        Assert.False(key.Verify(SshSignatureAlgorithm.Ed25519, data, Blob(signature[..63])));
        Assert.False(key.Verify(SshSignatureAlgorithm.Ed25519, data, Blob([.. signature, 0])));
        Assert.False(key.Verify(SshSignatureAlgorithm.Ed25519, data, Blob([])));
    }

    // Each platform has its own exception for a point that is none: Windows says that it does not support it. The signature is
    // one that holds under the true key, so the platform gets to see the point. A platform that reduced a coordinate would take
    // one with the prime of the field added for the same point, and a P-521 key would have more than a hundred blobs.
    [Fact]
    public void A_point_that_is_not_on_its_curve_loads_and_verifies_nothing()
    {
        BigInteger prime = (BigInteger.One << 521) - 1;
        foreach (Sample sample in Samples()[1..4])
        {
            byte[] blob = sample.Key.Blob;
            Assert.True(SshCurve.TryGet("nist" + sample.Name, out SshCurve? curve), sample.Name);
            int size = curve.FieldSize;
            int x = blob.Length - (2 * size);
            int y = blob.Length - size;
            List<(string Name, byte[] Blob)> rows =
            [
                ("off the curve", [.. blob[..^1], (byte)(blob[^1] ^ 1)]),
                ("0, 0", [.. blob[..x], .. new byte[2 * size]]),
                ("x and y swapped", [.. blob[..x], .. blob[y..], .. blob[x..y]]),
                ("all bits set", [.. blob[..x], .. Enumerable.Repeat((byte)0xFF, 2 * size)]),
            ];
            if (sample.Name == "p521")
            {
                rows.Add(("the prime added to x", [.. blob[..x], .. Added(blob[x..y], prime), .. blob[y..]]));
                rows.Add(("the prime added to y", [.. blob[..y], .. Added(blob[y..], prime)]));
            }

            foreach ((string name, byte[] other) in rows)
            {
                SshPublicKey key = SshPublicKey.FromBlob(other);
                Assert.True(key.IsSupported);
                Assert.False(key.Verify(sample.Algorithm, sample.Data, sample.Signature), $"{sample.Name}: {name}");
                Assert.False(key.Verify(sample.Algorithm, sample.Data, sample.Signature), $"{sample.Name}: {name}, once more");
            }
        }
    }

    // Moduli that are no product of two primes, at both ends of what is allowed: a platform may refuse them in its own way.
    [Fact]
    public void An_rsa_key_nobody_made_verifies_nothing()
    {
        (BigInteger Exponent, BigInteger Modulus)[] numbers =
        [
            (3, (BigInteger.One << 1023) + 1),
            (3, (BigInteger.One << 1024) - 1),
            (65_537, (BigInteger.One << 1024) + 1),
            ((BigInteger.One << 64) - 1, (BigInteger.One << 16_383) + 1),
        ];
        foreach ((BigInteger exponent, BigInteger modulus) in numbers)
        {
            SshPublicKey key = SshPublicKey.FromBlob(KeyWire.Rsa(exponent, modulus));
            byte[][] signatures =
            [
                [],
                [1],
                [.. Enumerable.Repeat((byte)0x5A, 128)],
                new byte[key.KeySize / 8],
            ];
            foreach (byte[] signature in signatures)
            {
                byte[] blob = [.. KeyWire.Text("rsa-sha2-512"), .. KeyWire.Field(signature)];
                Assert.False(key.Verify(SshSignatureAlgorithm.RsaSha512, [1, 2, 3], blob), $"{key.KeySize} bits");
            }
        }
    }

    [Fact]
    public void A_key_of_an_unknown_type_verifies_nothing()
    {
        Sample sample = Samples()[0];
        SshPublicKey key = SshPublicKey.FromBlob([.. KeyWire.Text("ssh-mldsa44-ed25519"), .. OpenSshKey.Ed25519.Blob]);

        Assert.All(Algorithms, algorithm => Assert.False(key.Verify(algorithm, sample.Data, sample.Signature)));
        Assert.False(sample.PublicKey.Verify((SshSignatureAlgorithm)99, sample.Data, sample.Signature));
    }

    // The threads meet at the first signature, which makes the platform's key, and go on with that one.
    [Fact]
    public void Several_threads_use_one_key()
    {
        foreach (Sample sample in Samples())
        {
            byte[] altered = [.. sample.Data, 0];
            int wrong = 0;
            Parallel.For(
                0,
                32,
                new ParallelOptions { MaxDegreeOfParallelism = 8 },
                i =>
                {
                    bool isGenuine = i % 2 == 0;
                    if (
                        sample.PublicKey.Verify(sample.Algorithm, isGenuine ? sample.Data : altered, sample.Signature)
                        != isGenuine
                    )
                    {
                        Interlocked.Increment(ref wrong);
                    }
                }
            );
            Assert.Equal((sample.Name, 0), (sample.Name, wrong));
        }
    }

    // PROTOCOL.sshsig of OpenSSH: the hash of the file, with the purpose it is signed for.
    internal static byte[] SignedFile(string purpose, ReadOnlySpan<byte> file) =>
        [
            .. "SSHSIG"u8,
            .. KeyWire.Text(purpose),
            .. KeyWire.Text(""),
            .. KeyWire.Text("sha512"),
            .. KeyWire.Field(SHA512.HashData(file)),
        ];

    private static byte[] Ecdsa(string name, byte[] r, byte[] s) =>
        [.. KeyWire.Text(name), .. KeyWire.Field([.. KeyWire.Field(r), .. KeyWire.Field(s)])];

    // The bytes of the two numbers in an ECDSA signature blob.
    private static (byte[] R, byte[] S) Numbers(byte[] signature, string name)
    {
        byte[] numbers = signature[(4 + name.Length + 4)..];
        int length = numbers[3];
        return (numbers[4..(4 + length)], numbers[(4 + length + 4)..]);
    }

    // The bytes of an mpint for a number of a fixed length.
    private static byte[] WithoutZeros(byte[] number) =>
        KeyWire.Mpint(new BigInteger(number, isUnsigned: true, isBigEndian: true))[4..];

    private static byte[] Added(byte[] coordinate, BigInteger prime)
    {
        BigInteger sum = new BigInteger(coordinate, isUnsigned: true, isBigEndian: true) + prime;
        byte[] bytes = sum.ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[coordinate.Length - bytes.Length], .. bytes];
    }
}
