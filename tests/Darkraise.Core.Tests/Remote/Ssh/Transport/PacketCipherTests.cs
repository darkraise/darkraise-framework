using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class PacketCipherTests
{
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_cipher_has_the_numbers_of_its_specification(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        using PacketCipher cipher = new PacketReference(suite, seed: 1).CreateCipher();

        Assert.Equal(4, cipher.HeaderSize);
        Assert.Equal(suite.BlockSize, cipher.BlockSize);
        Assert.Equal(suite.CountsLengthField, cipher.CountsLengthField);
        Assert.Equal(suite.TagSize, cipher.TagSize);
        if (suite.Cipher is { } algorithm)
        {
            Assert.Equal((suite.KeySize, suite.IvSize, suite.MacKeySize), PacketCipher.SizesOf(algorithm, suite.Mac));
        }
    }

    [Theory]
    [MemberData(nameof(OpenSshCapture.Names), MemberType = typeof(OpenSshCapture))]
    public void A_packet_is_the_one_that_OpenSSH_accepted(string name)
    {
        OpenSshCapture capture = OpenSshCapture.Of(name);
        using PacketCipher cipher = capture.Server().CreateCipher();
        for (int i = 0; i < capture.Reply.Length; i++)
        {
            byte[] packet = [.. Convert.FromHexString(capture.Reply[i]), .. new byte[cipher.TagSize]];

            cipher.Seal(capture.FirstSequenceNumber + (uint)i, packet);

            Assert.Equal(capture.ReplyOnTheWire[i], Convert.ToHexStringLower(packet));
        }
    }

    // hmac-sha1-etm@openssh.com is the encrypt-then-MAC of the two others with another hash. The start of a connection under
    // aes128-ctr, taken as those of OpenSshCapture were: the first two packets of OpenSSH's client behind its NEWKEYS, and the
    // first two that it accepted.
    [Fact]
    public void Packets_with_SHA1_and_encrypt_then_MAC_are_those_of_OpenSSH()
    {
        using PacketCipher fromClient = Create(
            "ffd91309c8a0af14c4c3f43fe19cd81e",
            "a4449fa47c44873a5c555857e943f959",
            "9de507200570af7acc50eb09cb483e06c122e660"
        );
        byte[] first = Convert.FromHexString(
            "000000202d22cdd3d2cdb2892a08437db752aaf0f67e3a38aacbae6986fae4bd84b74126738fdf2104f7d3b88e6a54df"
                + "dd2de54d1f263dd8"
        );
        byte[] second = Convert.FromHexString(
            "000000308c9aefe8b0ec27f6c9da579dbd8c94357bfa32cfd073d1d2b71aa64cd10b0146a92e1276ff4eed7cfa83b4a9"
                + "0c8320385986a743d6ae638225c1a6cdcebc0bcf80a72285"
        );
        Assert.True(fromClient.TryOpen(3, first));
        Assert.True(fromClient.TryOpen(4, second));
        Assert.Equal(OpenSshCapture.ServiceRequest, PacketReference.PayloadOf(first[..^20]));
        Assert.Equal(OpenSshCapture.LoginRequest, PacketReference.PayloadOf(second[..^20]));

        using PacketCipher toClient = Create(
            "225ef6d143a5ff28cd3f319d939e42d1",
            "f59a0e24bc45d3b8ab02f63328881df8",
            "ae5f62fe6cdd196dfffa5ef6fe792fb2a11af80e"
        );
        Assert.Equal(
            "00000020bcafc7c73e34ce42a8c65061400750c7a22631555a0a17549c5915097a14956f13a39cf0560fe38b5355fbdb"
                + "e8d9f2a51eabf4ff",
            Sealed(3, "000000200e060000000c7373682d757365726175746870e018e0f089c553426b6d42abca")
        );
        Assert.Equal(
            "00000010c54c8c31e1287b64101ec1cb61fceda67cf9e65447336f9ee59d72ffd27f218583fd5662",
            Sealed(4, "000000100e34a6ba8123afea6a87665afc578862")
        );

        static PacketCipher Create(string key, string iv, string macKey) =>
            PacketCipher.Create(
                SshCipherAlgorithm.Aes128Ctr,
                SshMacAlgorithm.HmacSha1Etm,
                Convert.FromHexString(key),
                Convert.FromHexString(iv),
                Convert.FromHexString(macKey)
            );

        string Sealed(uint sequenceNumber, string plain)
        {
            byte[] packet = [.. Convert.FromHexString(plain), .. new byte[20]];
            toClient.Seal(sequenceNumber, packet);
            return Convert.ToHexStringLower(packet);
        }
    }

    // RFC 4253 section 6.4 and RFC 6668 section 2: the key of a MAC is as long as its hash. The three that are not
    // encrypt-then-MAC cover the packet in the clear, and it is encrypted with its length: a whole block has to be there to read
    // that.
    [Fact]
    public void Every_MAC_goes_with_both_ciphers_in_counter_mode()
    {
        (SshMacAlgorithm Mac, int Size, int Header)[] macs =
        [
            (SshMacAlgorithm.HmacSha512Etm, 64, 4),
            (SshMacAlgorithm.HmacSha256Etm, 32, 4),
            (SshMacAlgorithm.HmacSha1Etm, 20, 4),
            (SshMacAlgorithm.HmacSha512, 64, 16),
            (SshMacAlgorithm.HmacSha256, 32, 16),
            (SshMacAlgorithm.HmacSha1, 20, 16),
        ];
        Assert.Equal(Enum.GetValues<SshMacAlgorithm>(), macs.Select(row => row.Mac).ToArray());
        foreach ((SshMacAlgorithm mac, int size, int header) in macs)
        {
            foreach (int keySize in new[] { 32, 16 })
            {
                SshCipherAlgorithm algorithm = keySize == 32 ? SshCipherAlgorithm.Aes256Ctr : SshCipherAlgorithm.Aes128Ctr;
                Assert.Equal((keySize, 16, size), PacketCipher.SizesOf(algorithm, mac));

                using PacketCipher cipher = PacketCipher.Create(algorithm, mac, new byte[keySize], new byte[16], new byte[size]);

                Assert.Equal((header, 16, size), (cipher.HeaderSize, cipher.BlockSize, cipher.TagSize));
                Assert.Equal(header == 16, cipher.CountsLengthField);
                foreach (int wrong in new[] { size - 1, size + 1 })
                {
                    var refusal = Assert.Throws<ArgumentException>(() =>
                        PacketCipher.Create(algorithm, mac, new byte[keySize], new byte[16], new byte[wrong])
                    );
                    Assert.Equal("macKey", refusal.ParamName);
                }
            }
        }
    }

    // Under Modern no byte is decrypted before a tag vouches for it but the length of ChaCha20, which has a key of its own.
    [Fact]
    public void Modern_has_no_cipher_that_decrypts_a_block_for_its_length()
    {
        SshAlgorithms modern = SshAlgorithms.Modern;
        foreach (SshCipherAlgorithm algorithm in modern.Ciphers)
        {
            bool isCounterMode = algorithm is SshCipherAlgorithm.Aes256Ctr or SshCipherAlgorithm.Aes128Ctr;
            SshMacAlgorithm?[] macs = isCounterMode ? [.. modern.Macs.Select(mac => (SshMacAlgorithm?)mac)] : [null];
            foreach (SshMacAlgorithm? mac in macs)
            {
                (int key, int iv, int macKey) = PacketCipher.SizesOf(algorithm, mac);
                using PacketCipher cipher = PacketCipher.Create(algorithm, mac, new byte[key], new byte[iv], new byte[macKey]);

                Assert.True(cipher.HeaderSize == 4, $"{algorithm} with {mac} reads {cipher.HeaderSize} bytes for a length");
            }
        }
    }

    // Small packets and a full CHANNEL_DATA, so that counter mode makes its keystream more than once. The sequence number wraps
    // on the way.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_run_of_packets_is_the_one_of_the_reference(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var reference = new PacketReference(suite, seed: 2);
        using PacketCipher sender = reference.CreateCipher();
        using PacketCipher receiver = reference.CreateCipher();
        uint sequenceNumber = uint.MaxValue - 20;
        foreach (int length in (int[])[.. Enumerable.Range(0, 40).Select(i => 1 + (23 * i)), 32_777])
        {
            byte[] plain = reference.Frame(PacketReference.Payload(length));
            byte[] expected = reference.Seal(sequenceNumber, plain);
            byte[] packet = [.. plain, .. new byte[suite.TagSize]];

            sender.Seal(sequenceNumber, packet);
            Assert.Equal(expected, packet);

            Assert.Equal((uint)plain.Length - 4, receiver.ReadLength(sequenceNumber, packet.AsSpan(0, receiver.HeaderSize)));
            Assert.True(receiver.TryOpen(sequenceNumber, packet), $"{length} bytes");
            Assert.Equal(plain, packet.AsSpan(0, plain.Length));
            sequenceNumber++;
        }
    }

    // The tag comes first: a packet that does not carry it is not decrypted, and the cipher goes on from where it stood.
    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_forged_packet_shows_nothing_and_moves_nothing(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 5);
        byte[] payload = PacketReference.Payload(30);
        byte[] packet = reference.Seal(0, reference.Frame(payload));
        byte[] forged = [.. packet];
        forged[^1] ^= 1;
        using PacketCipher cipher = reference.CreateCipher();

        Assert.False(cipher.TryOpen(0, forged));
        Assert.True(forged.AsSpan().IndexOf(payload) < 0, "the refused packet holds its payload in the clear");

        Assert.True(cipher.TryOpen(0, packet));
        Assert.Equal(5, packet.AsSpan().IndexOf(payload));
    }

    // RFC 5647 section 7.1: the last eight bytes of the nonce are a number of their own, and the four before them never change.
    [Fact]
    public void The_counter_of_AES_GCM_wraps_without_a_carry()
    {
        byte[] key = PacketReference.Bytes(3, 32);
        byte[] plain = PacketReference.Frame(PacketReference.Payload(20), padding: 11);
        using var platform = new AesGcm(key, tagSizeInBytes: 16);
        using PacketCipher cipher = PacketCipher.Create(
            SshCipherAlgorithm.Aes256Gcm,
            mac: null,
            key,
            Convert.FromHexString("a1a2a3a4ffffffffffffffff"),
            macKey: []
        );
        foreach (string nonce in new[] { "a1a2a3a4ffffffffffffffff", "a1a2a3a40000000000000000", "a1a2a3a40000000000000001" })
        {
            byte[] expected = [.. plain, .. new byte[16]];
            platform.Encrypt(
                Convert.FromHexString(nonce),
                plain.AsSpan(4),
                expected.AsSpan(4, 32),
                expected.AsSpan(36),
                plain.AsSpan(0, 4)
            );
            byte[] packet = [.. plain, .. new byte[16]];

            cipher.Seal(sequenceNumber: 0, packet);

            Assert.Equal(expected, packet);
        }
    }

    // AES takes a key of 16 bytes as gladly as one of 32, so nothing else would notice the wrong one.
    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void Keys_of_another_size_are_refused(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        SshCipherAlgorithm cipher = suite.Cipher.GetValueOrDefault();

        Refused("key", suite.KeySize + 1, suite.IvSize, suite.MacKeySize);
        Refused("key", suite.KeySize == 16 ? 32 : 16, suite.IvSize, suite.MacKeySize);
        Refused("iv", suite.KeySize, suite.IvSize + 1, suite.MacKeySize);
        Refused("macKey", suite.KeySize, suite.IvSize, suite.MacKeySize + 1);

        void Refused(string parameter, int key, int iv, int macKey)
        {
            var refusal = Assert.Throws<ArgumentException>(() =>
                PacketCipher.Create(cipher, suite.Mac, new byte[key], new byte[iv], new byte[macKey])
            );
            Assert.Equal(parameter, refusal.ParamName);
        }
    }

    [Fact]
    public void Counter_mode_needs_a_mac_and_no_other_cipher_takes_one()
    {
        foreach (SshCipherAlgorithm cipher in Enum.GetValues<SshCipherAlgorithm>())
        {
            bool isCounterMode = cipher is SshCipherAlgorithm.Aes256Ctr or SshCipherAlgorithm.Aes128Ctr;
            SshMacAlgorithm?[] wrong = isCounterMode
                ? [null]
                : [.. Enum.GetValues<SshMacAlgorithm>().Select(mac => (SshMacAlgorithm?)mac)];
            foreach (SshMacAlgorithm? mac in wrong)
            {
                Assert.Throws<ArgumentException>(() => PacketCipher.SizesOf(cipher, mac));
                Assert.Throws<ArgumentException>(() => PacketCipher.Create(cipher, mac, [], [], []));
            }
        }

        Assert.Throws<ArgumentException>(() => PacketCipher.SizesOf((SshCipherAlgorithm)99, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => PacketCipher.SizesOf(SshCipherAlgorithm.Aes256Ctr, (SshMacAlgorithm)99));
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_disposed_cipher_works_no_more(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 4);
        PacketCipher cipher = reference.CreateCipher();
        byte[] packet = reference.Seal(0, reference.Frame(PacketReference.Payload(5)));

        cipher.Dispose();
        cipher.Dispose();

        Assert.Throws<ObjectDisposedException>(() => cipher.TryOpen(0, packet));
        Assert.Throws<ObjectDisposedException>(() => cipher.Seal(0, packet));
    }

    // It is no key, but it comes out of the same secret as the keys.
    [Fact]
    public void Dispose_clears_the_nonce_of_AES_GCM()
    {
        var cipher = new GcmPacketCipher(new byte[32], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        byte[] nonce = NonceOf(cipher);
        Assert.Equal(1, nonce[0]);

        cipher.Dispose();

        Assert.Equal(new byte[12], nonce);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nonce")]
    private static extern ref byte[] NonceOf(GcmPacketCipher cipher);
}
