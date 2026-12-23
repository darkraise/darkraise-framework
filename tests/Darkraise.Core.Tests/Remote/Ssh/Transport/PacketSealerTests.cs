using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class PacketSealerTests
{
    // What the last user of a pooled buffer has left in it.
    private const byte Stale = 0xA5;

    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_payload_of_every_length_is_framed_and_sealed(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var reference = new PacketReference(suite, seed: 10);
        using var sealer = new PacketSealer();
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        int stale = 0;
        for (int length = 1; length <= 300; length++)
        {
            byte[] payload = PacketReference.Payload(length);
            byte[] packet = StaleBuffer(payload);

            int size = sealer.Seal(packet, length);

            byte[] plain = reference.Open((uint)length - 1, packet);
            int padding = reference.LeastPadding(length, suite.BlockSize);
            Assert.Equal(PacketReference.Frame(payload, padding)[..^padding], plain[..^padding]);
            Assert.Equal(plain.Length + suite.TagSize, size);
            Assert.False(packet.AsSpan(size).ContainsAnyExcept(Stale), $"{length} bytes: written behind the packet");
            stale += plain.AsSpan(^padding..).Count(Stale);
        }

        // Of more than 2,000 random bytes about ten have that value by chance.
        Assert.True(stale < 100, $"{stale} bytes of padding were never written");
    }

    // USERAUTH_REQUEST and USERAUTH_INFO_RESPONSE, which may hold a password.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_message_of_the_login_hides_its_length_in_blocks_of_64(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var reference = new PacketReference(suite, seed: 20);
        using var sealer = new PacketSealer();
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        int most = 0;
        foreach (byte number in new byte[] { 50, 61 })
        {
            for (int length = 1; length <= 130; length++)
            {
                byte[] payload = [number, .. PacketReference.Bytes(length, length - 1)];
                byte[] packet = StaleBuffer(payload);

                int size = sealer.Seal(packet, length);

                byte[] plain = reference.Open(sealer.SequenceNumber - 1, packet);
                int counted = plain.Length - (suite.CountsLengthField ? 0 : 4);
                Assert.True(counted % 64 == 0, $"message {number} of {length} bytes: a packet of {counted}");
                Assert.InRange((int)plain[4], 4, 67);
                Assert.Equal(payload, PacketReference.PayloadOf(plain));
                most = Math.Max(most, size - length);
            }
        }

        // The constant holds for the longest MAC, which has 64 bytes.
        Assert.Equal(PacketSealer.MaxOverhead - 64 + suite.TagSize, most);
    }

    [Fact]
    public void Every_other_message_is_padded_to_its_block()
    {
        using var sealer = new PacketSealer();
        for (int number = 1; number <= byte.MaxValue; number++)
        {
            int size = sealer.Seal(StaleBuffer([(byte)number, 1, 2]), 3);

            Assert.True(size == (number is 50 or 61 ? 64 : 16), $"message {number}: a packet of {size}");
        }
    }

    [Fact]
    public void Padding_is_never_used_twice()
    {
        using var sealer = new PacketSealer();
        List<byte> all = [];
        for (int i = 0; i < 1_000; i++)
        {
            byte[] packet = StaleBuffer(PacketReference.Payload(1 + (i % 8)));
            int size = sealer.Seal(packet, 1 + (i % 8));
            all.AddRange(packet.AsSpan((size - packet[4])..size));
        }

        byte[] padding = [.. all];
        HashSet<ulong> seen = [];
        for (int i = 0; i + 8 <= padding.Length; i++)
        {
            Assert.True(seen.Add(BinaryPrimitives.ReadUInt64LittleEndian(padding.AsSpan(i))), $"the 8 bytes at {i} came before");
        }
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void New_keys_hold_from_the_next_packet_on(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        foreach (bool isStrict in new[] { false, true })
        {
            var first = new PacketReference(suite, seed: 30);
            var second = new PacketReference(suite, seed: 40);
            using var sealer = new PacketSealer();
            Assert.Equal((0u, 0L, 0L), (sealer.SequenceNumber, sealer.Packets, sealer.Bytes));

            byte[] packet = StaleBuffer([SshMessage.NewKeys]);
            Assert.Equal(16, sealer.Seal(packet, 1));
            Assert.Equal("0000000c0a15", Convert.ToHexStringLower(packet.AsSpan(0, 6)));
            Assert.Equal((1u, 1L, 16L), (sealer.SequenceNumber, sealer.Packets, sealer.Bytes));

            sealer.ChangeKeys(first.CreateCipher(), isStrict);
            uint next = isStrict ? 0u : 1u;
            Assert.Equal((next, 0L, 0L), (sealer.SequenceNumber, sealer.Packets, sealer.Bytes));
            long bytes = 0;
            foreach (byte[] payload in (byte[][])[PacketReference.Payload(70), [SshMessage.NewKeys]])
            {
                packet = StaleBuffer(payload);
                bytes += sealer.Seal(packet, payload.Length);
                Assert.Equal(payload, PacketReference.PayloadOf(first.Open(next++, packet)));
            }

            Assert.Equal((next, 2L, bytes), (sealer.SequenceNumber, sealer.Packets, sealer.Bytes));

            sealer.ChangeKeys(second.CreateCipher(), isStrict);
            packet = StaleBuffer([SshMessage.UserAuthSuccess]);
            sealer.Seal(packet, 1);
            Assert.Equal([SshMessage.UserAuthSuccess], PacketReference.PayloadOf(second.Open(isStrict ? 0u : next, packet)));
        }
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void The_sequence_number_wraps(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 50);
        byte[] payload = PacketReference.Payload(9);
        using var sealer = new PacketSealer();
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        SetSequenceNumber(sealer, uint.MaxValue);
        foreach (uint sequenceNumber in new[] { uint.MaxValue, 0u, 1u })
        {
            Assert.Equal(sequenceNumber, sealer.SequenceNumber);
            byte[] packet = StaleBuffer(payload);

            sealer.Seal(packet, payload.Length);

            Assert.Equal(payload, PacketReference.PayloadOf(reference.Open(sequenceNumber, packet)));
        }
    }

    // A buffer that is too short is refused before anything is written, counted or encrypted.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_packet_needs_a_payload_and_room(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var reference = new PacketReference(suite, seed: 60);
        byte[] payload = PacketReference.Payload(40);
        int size = 5 + payload.Length + reference.LeastPadding(payload.Length, suite.BlockSize) + suite.TagSize;
        byte[] packet = StaleBuffer(payload);
        byte[] before = [.. packet];
        using var sealer = new PacketSealer();
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);

        Assert.Throws<ArgumentOutOfRangeException>(() => sealer.Seal(packet, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => sealer.Seal(packet, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sealer.Seal(packet, packet.Length - 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => sealer.Seal(packet, int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => sealer.Seal([], 1));
        Assert.Throws<ArgumentException>(() => sealer.Seal(packet, packet.Length - 5));
        Assert.Throws<ArgumentException>(() => sealer.Seal(packet.AsSpan(0, size - 1), payload.Length));
        Assert.Equal(before, packet);
        Assert.Equal((0u, 0L, 0L), (sealer.SequenceNumber, sealer.Packets, sealer.Bytes));

        Assert.Equal(size, sealer.Seal(packet.AsSpan(0, size), payload.Length));
        Assert.Equal(payload, PacketReference.PayloadOf(reference.Open(0, packet)));
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_cipher_is_disposed_when_the_next_one_comes_and_with_the_sealer(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 70);
        PacketCipher first = reference.CreateCipher();
        PacketCipher second = reference.CreateCipher();
        byte[] packet = StaleBuffer(PacketReference.Payload(9));
        var sealer = new PacketSealer();
        Assert.Throws<ArgumentNullException>(() => sealer.ChangeKeys(null!, restartSequence: false));
        sealer.ChangeKeys(first, restartSequence: false);

        sealer.ChangeKeys(second, restartSequence: false);
        Assert.Throws<ObjectDisposedException>(() => first.Seal(0, packet));
        sealer.Seal(packet, 9);

        sealer.Dispose();
        sealer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => second.Seal(0, packet));
        Assert.Throws<ObjectDisposedException>(() => sealer.Seal(packet, 9));
    }

    // Both halves of a direction, with a keystroke, a full CHANNEL_DATA and enough packets to draw new padding.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void Sealing_and_opening_allocate_nothing(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 80);
        using var sealer = new PacketSealer();
        using var opener = new PacketOpener(RemoteLimits.Default);
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        opener.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        byte[] packet = StaleBuffer(PacketReference.Payload(32_777));
        Exchange(32_777, 2);
        Exchange(10, 200);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Exchange(32_777, 2);
        Exchange(10, 200);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Exchange(int payloadLength, int packets)
        {
            for (int i = 0; i < packets; i++)
            {
                int size = sealer.Seal(packet, payloadLength);
                if (
                    opener.TryOpen(packet.AsSpan(0, size - 1), out _, out int asked)
                    || asked != size
                    || !opener.TryOpen(packet, out ReadOnlySpan<byte> payload, out int opened)
                    || opened != size
                    || payload.Length != payloadLength
                )
                {
                    throw new InvalidOperationException("The packet did not open when it was whole.");
                }
            }
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_SequenceNumber")]
    private static extern void SetSequenceNumber(PacketSealer sealer, uint value);

    // The payload in its place, with room for the largest packet and some bytes behind it.
    private static byte[] StaleBuffer(byte[] payload)
    {
        byte[] buffer = new byte[payload.Length + PacketSealer.MaxOverhead + 10];
        Array.Fill(buffer, Stale);
        payload.CopyTo(buffer, PacketSealer.PayloadOffset);
        return buffer;
    }
}
