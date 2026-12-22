using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

// The construction has no published vectors. The answers below were worked out with OpenSSL 4.1.1 (its ChaCha20 with a 64-bit
// counter and nonce, and its Poly1305) from OpenSSH's PROTOCOL.chacha20poly1305, under the key of the bytes 0 to 63.
public sealed class OpenSshChaChaPolyTests
{
    // One keystroke as a packet: its length, its padding length, SSH_MSG_CHANNEL_DATA with one byte, and the padding.
    [Fact]
    public void A_packet_is_the_one_openssl_makes()
    {
        const uint SequenceNumber = 0x01020304;
        byte[] plaintext = Convert.FromHexString("000000180d5e000000000000000177aaaaaaaaaaaaaaaaaaaaaaaaaa");
        byte[] ciphertext = Convert.FromHexString("bc7980639b9c1cb2db1126a9d46c535602eaf0deab87be7d9913c774");
        byte[] expectedTag = Convert.FromHexString("79ee2d3829eb0c5e09c097a9731e3a7f");
        using var cipher = new OpenSshChaChaPoly(Key());

        byte[] packet = [.. plaintext];
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        cipher.Seal(SequenceNumber, packet, tag);

        Assert.Equal(ciphertext, packet);
        Assert.Equal(expectedTag, tag);
        Assert.Equal(24u, cipher.DecryptLength(SequenceNumber, packet.AsSpan(0, OpenSshChaChaPoly.LengthSize)));
        Assert.True(cipher.TryOpen(SequenceNumber, packet, tag));
        Assert.Equal(plaintext, packet);
    }

    // The SHA-256 of the encrypted packet with its tag, for a payload whose byte i is 7i plus the sequence number.
    [Theory]
    [InlineData(0u, 0, "b8db36c8b99afecab15e1dfa93949f6074192932af7c25e137de5b3895e183b5")]
    [InlineData(1u, 8, "72bc2ea7b35e1c8fbebdc25e66bbb39f763d2ad93cc9d656f95b97363f76e4dd")]
    [InlineData(0u, 24, "cab16287bc8b742c7c8cd252f3e5c85ece17339b02a2994d2b97fb0157ec48c4")]
    [InlineData(4294967295u, 64, "24af53d73db78fec2c6566906ebdae11184a82f12bc44664e55db76bc2bd82fe")]
    [InlineData(1u, 65, "08d32d9ae5f2bc36e882cce0528c1b64ec694e8abef85e069887d845198c9462")]
    [InlineData(4294967295u, 1100, "304cd53053c49b42d062da3b4eed70605911e23c891958c2df4e9526223ffb1b")]
    [InlineData(7u, 32784, "a3f1cc0bc82d10ded3701d49fd20928189c3031bfbe808a0c6d22a481714aab5")]
    public void A_packet_of_any_length_is_the_one_openssl_makes(uint sequenceNumber, int length, string digest)
    {
        byte[] packet = Packet(length, i => (byte)((7 * (uint)i) + sequenceNumber));
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        using var cipher = new OpenSshChaChaPoly(Key());

        cipher.Seal(sequenceNumber, packet, tag);

        Assert.Equal(digest, Convert.ToHexStringLower(SHA256.HashData([.. packet, .. tag])));
    }

    // With 32 zero bits before the sequence number the standard AEAD has the same nonce, so it encrypts the payload alike.
    [Fact]
    public void A_payload_is_encrypted_as_by_the_platforms_aead()
    {
        Assert.SkipUnless(ChaCha20Poly1305.IsSupported, "This platform has no ChaCha20-Poly1305.");
        using var cipher = new OpenSshChaChaPoly(Key());
        using var platform = new ChaCha20Poly1305(Key().AsSpan(0, 32));
        foreach (uint sequenceNumber in new[] { 0u, 1u, 0x01020304u, uint.MaxValue })
        {
            byte[] packet = Packet(1500, i => (byte)(i * i));
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), sequenceNumber);
            byte[] expected = new byte[1500];
            platform.Encrypt(nonce, packet.AsSpan(4), expected, new byte[16]);

            cipher.Seal(sequenceNumber, packet, new byte[OpenSshChaChaPoly.TagSize]);

            Assert.Equal(expected, packet.AsSpan(4));
        }
    }

    [Fact]
    public void A_packet_opens_to_what_was_sealed()
    {
        using var sender = new OpenSshChaChaPoly(Key());
        using var receiver = new OpenSshChaChaPoly(Key());
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        foreach (uint sequenceNumber in new[] { 0u, 1u, uint.MaxValue })
        {
            foreach (int length in new[] { 0, 1, 8, 16, 60, 64, 252, 256, 257, 508, 512, 1100, 32784 })
            {
                byte[] plaintext = Packet(length, i => (byte)(i ^ (i >> 8)));
                byte[] packet = [.. plaintext];
                sender.Seal(sequenceNumber, packet, tag);
                Assert.False(packet.AsSpan().SequenceEqual(plaintext));

                Assert.Equal((uint)length, receiver.DecryptLength(sequenceNumber, packet.AsSpan(0, 4)));
                Assert.True(receiver.TryOpen(sequenceNumber, packet, tag), $"{length} bytes, packet {sequenceNumber}");
                Assert.True(packet.AsSpan().SequenceEqual(plaintext), $"{length} bytes, packet {sequenceNumber}");
            }
        }
    }

    [Fact]
    public void A_packet_with_any_bit_altered_is_refused_and_left_as_it_was()
    {
        using var cipher = new OpenSshChaChaPoly(Key());
        byte[] packet = Packet(40, i => (byte)i);
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        cipher.Seal(1, packet, tag);
        for (int bit = 0; bit < 8 * (packet.Length + tag.Length); bit++)
        {
            byte[] altered = [.. packet, .. tag];
            altered[bit / 8] ^= (byte)(1 << (bit % 8));
            byte[] refused = [.. altered];

            bool opened = cipher.TryOpen(1, refused.AsSpan(0, packet.Length), refused.AsSpan(packet.Length));

            Assert.False(opened, $"bit {bit}");
            Assert.True(refused.AsSpan().SequenceEqual(altered), $"bit {bit}");
        }

        Assert.True(cipher.TryOpen(1, packet, tag));
    }

    [Fact]
    public void A_packet_is_refused_under_another_sequence_number_or_key()
    {
        byte[] packet = Packet(40, i => (byte)i);
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        using var cipher = new OpenSshChaChaPoly(Key());
        cipher.Seal(uint.MaxValue, packet, tag);
        byte[] ciphertext = [.. packet];

        Assert.False(cipher.TryOpen(0, packet, tag));
        Assert.False(cipher.TryOpen(uint.MaxValue - 1, packet, tag));
        byte[] otherKey = Key();
        otherKey[0] ^= 1;
        using (var other = new OpenSshChaChaPoly(otherKey))
        {
            Assert.False(other.TryOpen(uint.MaxValue, packet, tag));
        }

        Assert.Equal(ciphertext, packet);
        Assert.True(cipher.TryOpen(uint.MaxValue, packet, tag));
    }

    [Fact]
    public void Sealing_and_opening_allocate_nothing()
    {
        using var cipher = new OpenSshChaChaPoly(Key());
        byte[] small = Packet(24, i => (byte)i);
        byte[] large = Packet(32784, i => (byte)i);
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        Exchange();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            Exchange();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Exchange()
        {
            foreach (byte[] packet in (ReadOnlySpan<byte[]>)[small, large])
            {
                cipher.Seal(7, packet, tag);
                bool opened =
                    cipher.DecryptLength(7, packet.AsSpan(0, 4)) == packet.Length - 4
                    && cipher.TryOpen(7, packet, tag)
                    && !cipher.TryOpen(7, packet, tag);
                if (!opened)
                {
                    throw new InvalidOperationException("The packet did not open once.");
                }
            }
        }
    }

    [Fact]
    public void A_disposed_cipher_works_no_more()
    {
        var cipher = new OpenSshChaChaPoly(Key());
        byte[] packet = Packet(8, i => (byte)i);
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];
        cipher.Seal(0, packet, tag);

        cipher.Dispose();
        cipher.Dispose();

        Assert.Throws<ObjectDisposedException>(() => cipher.Seal(0, packet, tag));
        Assert.Throws<ObjectDisposedException>(() => cipher.TryOpen(0, packet, tag));
        Assert.Throws<ObjectDisposedException>(() => cipher.DecryptLength(0, packet.AsSpan(0, 4)));
    }

    // A pinned array counts as the oldest generation from the start; one that a collection may move starts in the youngest.
    [Fact]
    public void The_key_is_never_moved_and_Dispose_clears_it()
    {
        var cipher = new OpenSshChaChaPoly(Key());
        uint[][] states = [PayloadStateOf(cipher), LengthStateOf(cipher)];
        foreach (uint[] state in states)
        {
            Assert.Equal(GC.MaxGeneration, GC.GetGeneration(state));
            Assert.True(state.AsSpan().ContainsAnyExcept(0u));
        }

        cipher.Dispose();
        Assert.All(states, state => Assert.Equal(new uint[ChaCha20.StateWords], state));
    }

    [Fact]
    public void A_span_of_a_wrong_length_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new OpenSshChaChaPoly(new byte[32]));
        Assert.Throws<ArgumentException>(() => new OpenSshChaChaPoly(new byte[65]));
        using var cipher = new OpenSshChaChaPoly(Key());
        Assert.Throws<ArgumentException>(() => cipher.DecryptLength(0, new byte[3]));
        Assert.Throws<ArgumentException>(() => cipher.DecryptLength(0, new byte[5]));
        Assert.Throws<ArgumentException>(() => cipher.Seal(0, new byte[3], new byte[16]));
        Assert.Throws<ArgumentException>(() => cipher.Seal(0, new byte[12], new byte[15]));
        Assert.Throws<ArgumentException>(() => cipher.TryOpen(0, new byte[3], new byte[16]));
        Assert.Throws<ArgumentException>(() => cipher.TryOpen(0, new byte[12], new byte[17]));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_payloadState")]
    private static extern ref uint[] PayloadStateOf(OpenSshChaChaPoly cipher);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lengthState")]
    private static extern ref uint[] LengthStateOf(OpenSshChaChaPoly cipher);

    private static byte[] Key() => [.. Enumerable.Range(0, OpenSshChaChaPoly.KeySize).Select(i => (byte)i)];

    // The payload behind its length, in the clear.
    private static byte[] Packet(int length, Func<int, byte> payload)
    {
        byte[] packet = new byte[OpenSshChaChaPoly.LengthSize + length];
        BinaryPrimitives.WriteInt32BigEndian(packet, length);
        for (int i = 0; i < length; i++)
        {
            packet[OpenSshChaChaPoly.LengthSize + i] = payload(i);
        }

        return packet;
    }
}
