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
            SshMacAlgorithm? wrong = isCounterMode ? null : SshMacAlgorithm.HmacSha256Etm;

            Assert.Throws<ArgumentException>(() => PacketCipher.SizesOf(cipher, wrong));
            Assert.Throws<ArgumentException>(() => PacketCipher.Create(cipher, wrong, [], [], []));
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
