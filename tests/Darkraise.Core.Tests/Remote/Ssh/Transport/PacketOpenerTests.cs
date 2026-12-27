using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class PacketOpenerTests
{
    // The reason codes of a DISCONNECT (RFC 4253 section 11.1).
    private const int ProtocolError = 2;
    private const int MacError = 5;

    // The least that RemoteLimits takes, so that a length just over it needs no large buffer.
    private const int MaxPacketLength = 35_000;

    private static readonly RemoteEndpoint Peer = new("peer.test", 22);

    // With the least padding, and for two packets in three with some blocks more, as RFC 4253 section 6 allows.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_payload_of_every_length_comes_out(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var reference = new PacketReference(suite, seed: 100);
        using PacketOpener opener = Opener(reference);
        long bytes = 0;
        for (int length = 1; length <= 300; length++)
        {
            byte[] payload = PacketReference.Payload(length);
            int padding = reference.LeastPadding(length, suite.BlockSize) + (length % 3 * suite.BlockSize);
            byte[] packet = reference.Seal((uint)length - 1, PacketReference.Frame(payload, padding));

            Assert.True(opener.TryOpen(packet, out ReadOnlySpan<byte> opened, out int size), $"{length} bytes");

            Assert.Equal(payload, opened);
            Assert.Equal(packet.Length, size);
            bytes += size;
        }

        Assert.Equal((300u, 300L, bytes), (opener.SequenceNumber, opener.Packets, opener.Bytes));
    }

    [Theory]
    [MemberData(nameof(OpenSshCapture.Names), MemberType = typeof(OpenSshCapture))]
    public void What_OpenSSH_sends_behind_its_NEWKEYS_opens(string name)
    {
        OpenSshCapture capture = OpenSshCapture.Of(name);
        using var opener = new PacketOpener(RemoteLimits.Default);
        foreach (byte number in new[] { SshMessage.KexInit, SshMessage.KexFirst, SshMessage.NewKeys })
        {
            Assert.True(opener.TryOpen(PacketReference.Frame([number, 0], padding: 9), out ReadOnlySpan<byte> clear, out _));
            Assert.Equal(number, clear[0]);
        }

        opener.ChangeKeys(capture.Client().CreateCipher(), capture.IsStrict);
        Assert.Equal(capture.FirstSequenceNumber, opener.SequenceNumber);
        byte[] sent = Convert.FromHexString(capture.Sent);

        Assert.True(opener.TryOpen(sent, out ReadOnlySpan<byte> payload, out int first));
        Assert.Equal(OpenSshCapture.ServiceRequest, payload);
        Assert.True(opener.TryOpen(sent.AsSpan(first), out payload, out int second));
        Assert.Equal(OpenSshCapture.LoginRequest, payload);
        Assert.Equal(sent.Length, first + second);
    }

    // The NEWKEYS with which the same client ended a rekey, its eighth packet under the keys of the capture. RFC 4253 section 6
    // asks for 16 bytes without the tag.
    [Fact]
    public void A_packet_of_12_bytes_as_OpenSSH_sends_it_under_ChaCha20_opens()
    {
        byte[] packet = Convert.FromHexString("7c3737daba47cd31a199bbf25a0b802ae7cfd1b1945e6f24e45dc4fb");
        using PacketOpener opener = Opener(OpenSshCapture.Of("chacha20-poly1305").Client());
        SetSequenceNumber(opener, 7);

        Assert.True(opener.TryOpen(packet, out ReadOnlySpan<byte> payload, out int size));

        Assert.Equal([SshMessage.NewKeys], payload.ToArray());
        Assert.Equal(12 + 16, size);
    }

    // NEWKEYS in the clear, one packet and NEWKEYS under the first keys, one packet under the second: they arrive at once, in two
    // parts cut at every offset, and byte by byte. The receiver checks at each step what the opener asks for.
    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_stream_cut_anywhere_opens_to_the_same_packets(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        foreach (bool isStrict in new[] { false, true })
        {
            var clear = new PacketReference(PacketSuite.Of("clear"), seed: 0);
            var first = new PacketReference(suite, seed: 110);
            var second = new PacketReference(suite, seed: 120);
            byte[][] payloads =
            [
                [SshMessage.NewKeys],
                PacketReference.Payload(17),
                [SshMessage.NewKeys],
                [SshMessage.UserAuthSuccess],
            ];
            byte[][] packets =
            [
                clear.Seal(0, clear.Frame(payloads[0])),
                first.Seal(isStrict ? 0u : 1u, first.Frame(payloads[1])),
                first.Seal(isStrict ? 1u : 2u, first.Frame(payloads[2])),
                second.Seal(isStrict ? 0u : 3u, second.Frame(payloads[3])),
            ];
            byte[] stream = [.. packets.SelectMany(packet => packet)];
            for (int cut = 0; cut <= stream.Length; cut++)
            {
                using var receiver = new Receiver(packets, payloads, [first.CreateCipher(), second.CreateCipher()], isStrict);
                receiver.Take(stream.AsSpan(..cut));
                receiver.Take(stream.AsSpan(cut..));
                Assert.Equal(packets.Length, receiver.Opened);
            }

            using var patient = new Receiver(packets, payloads, [first.CreateCipher(), second.CreateCipher()], isStrict);
            foreach (byte arrived in stream)
            {
                patient.Take([arrived]);
            }

            Assert.Equal(packets.Length, patient.Opened);
        }
    }

    // Every bit of the length, and one bit of each byte behind it, the tag included. Other bytes follow the packet, so that it is
    // whole for any length the opener takes.
    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_flipped_bit_is_refused(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        var sender = new PacketReference(suite, seed: 130);
        byte[] plain = sender.Frame(PacketReference.Payload(20));
        byte[] packet = sender.Seal(0, plain);
        byte[] behind = PacketReference.Bytes(131, MaxPacketLength + 100);
        for (int i = 0; i < 32 + packet.Length - 4; i++)
        {
            (int at, int bit) = i < 32 ? (i / 8, i % 8) : (i - 28, i % 8);
            byte[] buffer = [.. packet, .. behind];
            buffer[at] ^= (byte)(1 << bit);
            using PacketOpener opener = Opener(new PacketReference(suite, seed: 130));

            RemoteProtocolException refusal = Refused(opener, buffer);

            uint length = (uint)plain.Length - 4;
            if (at < 4)
            {
                length ^= (uint)(1 << bit) << (8 * (3 - at));
            }

            bool isFramed = length is >= 6 and <= MaxPacketLength && length % suite.BlockSize == 0;
            Assert.True(refusal.CodeToSend == (isFramed ? MacError : ProtocolError), $"byte {at}, bit {bit}: {refusal.Message}");
        }
    }

    // Without a tag only a length or a padding that cannot be is noticed. Anything else comes through as it was altered.
    [Fact]
    public void In_the_clear_a_flipped_bit_meets_the_framing_alone()
    {
        byte[] packet = PacketReference.Frame(PacketReference.Payload(17), padding: 10);
        for (int i = 0; i < 8 * packet.Length; i++)
        {
            byte[] altered = [.. packet];
            altered[i / 8] ^= (byte)(1 << (i % 8));
            byte[] before = [.. altered];
            uint length = BinaryPrimitives.ReadUInt32BigEndian(altered);
            int padding = altered[4];
            using var opener = new PacketOpener(new RemoteLimits { MaxPacketLength = MaxPacketLength }, Peer);

            if (length is < 6 or > MaxPacketLength || (4 + length) % 8 != 0)
            {
                Assert.Equal(ProtocolError, Refused(opener, altered).CodeToSend);
            }
            else if (4 + length > altered.Length)
            {
                Assert.False(opener.TryOpen(altered, out _, out int asked));
                Assert.Equal(4 + length, (uint)asked);
            }
            else if (padding < 4 || padding > length - 2)
            {
                Assert.Equal(ProtocolError, Refused(opener, altered).CodeToSend);
            }
            else
            {
                Assert.True(opener.TryOpen(altered, out ReadOnlySpan<byte> payload, out int size));
                Assert.Equal(4 + length, (uint)size);
                Assert.Equal(before[5..(size - padding)], payload.ToArray());
            }
        }
    }

    // The opener sees the header and nothing else: a length that it takes makes it ask for the packet, any other one ends the
    // connection before a buffer could grow for it.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void A_length_is_judged_by_the_header_alone(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        uint lengthField = suite.CountsLengthField ? 4u : 0u;

        // The limit itself is a length that every cipher takes.
        uint most = 35_008 - lengthField;
        uint[] lengths =
        [
            .. Enumerable.Range(0, 100).Select(length => (uint)length),
            .. Enumerable.Range(-40, 81).Select(offset => (uint)(most + offset)),
            1u << 18,
            int.MaxValue,
            1u << 31,
            uint.MaxValue - 3,
            uint.MaxValue,
        ];
        foreach (uint length in lengths)
        {
            var reference = new PacketReference(suite, seed: 140);
            using PacketOpener opener = Opener(reference, maxPacketLength: (int)most);
            byte[] header = reference.Header(0, length);

            if (length > most)
            {
                RemoteProtocolException refusal = Refused(opener, header);
                Assert.Equal(nameof(RemoteLimits.MaxPacketLength), refusal.Limit);
                Assert.Equal(ProtocolError, refusal.CodeToSend);
                Assert.Contains(nameof(RemoteLimits.MaxPacketLength), refusal.Message, StringComparison.Ordinal);
                Assert.Contains(most.ToString(CultureInfo.InvariantCulture), refusal.Message, StringComparison.Ordinal);
            }
            else if (length < 6 || (lengthField + length) % suite.BlockSize != 0)
            {
                RemoteProtocolException refusal = Refused(opener, header);
                Assert.Null(refusal.Limit);
                Assert.Equal(ProtocolError, refusal.CodeToSend);
            }
            else
            {
                Assert.False(opener.TryOpen(header, out _, out int asked), $"a length of {length}");
                Assert.Equal(4 + length + (uint)suite.TagSize, (uint)asked);
            }
        }
    }

    // The tag vouches for all of these packets. The length covers the padding length, at least one byte of payload and at least
    // four of padding.
    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void Padding_has_4_bytes_or_more_and_leaves_a_payload(string name)
    {
        PacketSuite suite = PacketSuite.Of(name);
        int length = suite.CountsLengthField ? 44 : 48;
        foreach (int padding in new[] { 0, 1, 3, 4, 5, length - 3, length - 2, length - 1, length, length + 1, 128, 255 })
        {
            var reference = new PacketReference(suite, seed: 150);
            byte[] plain = PacketReference.Frame(PacketReference.Payload(length - 5), padding: 4);
            plain[4] = (byte)padding;
            byte[] packet = reference.Seal(0, plain);
            using PacketOpener opener = Opener(reference);

            if (padding is < 4 || padding > length - 2)
            {
                Assert.Equal(ProtocolError, Refused(opener, packet).CodeToSend);
            }
            else
            {
                Assert.True(opener.TryOpen(packet, out ReadOnlySpan<byte> payload, out _), $"{padding} bytes of padding");
                Assert.Equal(plain[5..^padding], payload.ToArray());
            }
        }
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void The_tag_is_judged_before_the_padding(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 160);
        byte[] plain = reference.Frame(PacketReference.Payload(20));
        plain[4] = 0;
        byte[] packet = reference.Seal(0, plain);
        byte[] forged = [.. packet];
        forged[^1] ^= 1;
        using PacketOpener opener = Opener(reference);
        using PacketOpener another = Opener(reference);

        Assert.Equal(ProtocolError, Refused(opener, packet).CodeToSend);
        Assert.Equal(MacError, Refused(another, forged).CodeToSend);
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Names), MemberType = typeof(PacketSuite))]
    public void The_message_number_0_is_refused(string name)
    {
        byte[][] payloads =
        [
            [0],
            [0, 1, 2, 3],
        ];
        foreach (byte[] payload in payloads)
        {
            var reference = new PacketReference(PacketSuite.Of(name), seed: 170);
            byte[] packet = reference.Seal(0, reference.Frame(payload));
            using PacketOpener opener = Opener(reference);

            Assert.Equal(ProtocolError, Refused(opener, packet).CodeToSend);
        }
    }

    // The first packet cut out, and the first packet sent twice.
    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_packet_out_of_its_place_is_refused(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 180);
        byte[] first = reference.Seal(0, reference.Frame(PacketReference.Payload(20)));
        byte[] second = reference.Seal(1, reference.Frame(PacketReference.Payload(20)));
        using PacketOpener skipped = Opener(reference);
        using PacketOpener repeated = Opener(reference);

        // The length of ChaCha20 is encrypted under the sequence number too, so there it may be the length that is refused.
        Refused(skipped, [.. second, .. PacketReference.Bytes(181, MaxPacketLength + 100)]);

        Assert.True(repeated.TryOpen([.. first], out _, out _));
        Refused(repeated, [.. first, .. PacketReference.Bytes(182, MaxPacketLength + 100)]);
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void The_sequence_number_wraps(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 190);
        byte[] payload = PacketReference.Payload(9);
        using PacketOpener opener = Opener(reference);
        SetSequenceNumber(opener, uint.MaxValue);
        foreach (uint sequenceNumber in new[] { uint.MaxValue, 0u, 1u })
        {
            Assert.Equal(sequenceNumber, opener.SequenceNumber);
            byte[] packet = reference.Seal(sequenceNumber, reference.Frame(payload));

            Assert.True(opener.TryOpen(packet, out ReadOnlySpan<byte> opened, out _));

            Assert.Equal(payload, opened);
        }
    }

    // Encrypt-and-MAC hides the length in the first block, which has to be decrypted where it stands before the length can be
    // read. To decrypt it a second time would spoil it, and so would a call before it is whole.
    [Fact]
    public void A_header_that_is_decrypted_in_place_is_read_once()
    {
        byte[] first = PacketReference.Frame(PacketReference.Payload(30), padding: 13);
        byte[] second = PacketReference.Frame(PacketReference.Payload(2), padding: 9);
        var cipher = new FirstBlockCipher();
        using PacketOpener opener = Opener(cipher);
        byte[] stream = [.. FirstBlockCipher.Encrypt(first), .. FirstBlockCipher.Encrypt(second)];
        int start = 0;
        foreach (byte[] plain in (byte[][])[first, second])
        {
            int size = plain.Length + FirstBlockCipher.Tag;
            for (int there = 0; there < size; there++)
            {
                Assert.False(opener.TryOpen(stream.AsSpan(start, there), out _, out int asked));
                Assert.Equal(there < FirstBlockCipher.Header ? FirstBlockCipher.Header : size, asked);
            }

            Assert.True(opener.TryOpen(stream.AsSpan(start), out ReadOnlySpan<byte> payload, out int taken));
            Assert.Equal(PacketReference.PayloadOf(plain), payload.ToArray());
            Assert.Equal(size, taken);
            start += taken;
        }

        Assert.Equal([FirstBlockCipher.Header, FirstBlockCipher.Header], cipher.Headers);
    }

    // Such a length was decrypted before anything vouched for it. A code of its own would tell whoever altered the block
    // something about its plaintext, so it is refused like a tag that does not hold, and only the exception says what was wrong.
    [Fact]
    public void A_length_out_of_a_decrypted_block_is_refused_like_a_tag()
    {
        foreach (uint length in new uint[] { 0, 6, 11, 13, 27, MaxPacketLength + 1, 1u << 31, uint.MaxValue })
        {
            byte[] block = new byte[FirstBlockCipher.Header];
            BinaryPrimitives.WriteUInt32BigEndian(block, length);
            byte[] header = FirstBlockCipher.Encrypt(block)[..^FirstBlockCipher.Tag];
            using PacketOpener opener = Opener(new FirstBlockCipher());

            RemoteProtocolException refusal = Refused(opener, header);

            Assert.Equal(MacError, refusal.CodeToSend);
            Assert.Equal(length > MaxPacketLength ? nameof(RemoteLimits.MaxPacketLength) : null, refusal.Limit);
        }
    }

    [Fact]
    public void Keys_change_between_two_packets_only()
    {
        byte[] packet = PacketReference.Frame(PacketReference.Payload(17), padding: 10);
        using var opener = new PacketOpener(RemoteLimits.Default);
        Assert.False(opener.TryOpen(packet.AsSpan(0, 3), out _, out _));
        opener.ChangeKeys(PacketCipher.Clear(), restartSequence: true);

        Assert.False(opener.TryOpen(packet.AsSpan(0, 4), out _, out _));
        Assert.Throws<InvalidOperationException>(() => opener.ChangeKeys(PacketCipher.Clear(), restartSequence: true));
        Assert.Throws<ArgumentNullException>(() => opener.ChangeKeys(null!, restartSequence: true));

        Assert.True(opener.TryOpen(packet, out _, out _));
        opener.ChangeKeys(PacketCipher.Clear(), restartSequence: true);
        Assert.Equal((0u, 0L, 0L), (opener.SequenceNumber, opener.Packets, opener.Bytes));
    }

    [Theory]
    [MemberData(nameof(PacketSuite.Encrypted), MemberType = typeof(PacketSuite))]
    public void A_cipher_is_disposed_when_the_next_one_comes_and_with_the_opener(string name)
    {
        var reference = new PacketReference(PacketSuite.Of(name), seed: 200);
        PacketCipher first = reference.CreateCipher();
        PacketCipher second = reference.CreateCipher();
        byte[] packet = reference.Seal(0, reference.Frame(PacketReference.Payload(9)));
        PacketOpener opener = Opener(first);

        opener.ChangeKeys(second, restartSequence: false);
        Assert.Throws<ObjectDisposedException>(() => first.TryOpen(0, [.. packet]));
        Assert.True(opener.TryOpen([.. packet], out _, out _));

        opener.Dispose();
        opener.Dispose();
        Assert.Throws<ObjectDisposedException>(() => second.TryOpen(1, [.. packet]));
        Assert.Throws<ObjectDisposedException>(() => opener.TryOpen([.. packet], out _, out _));
    }

    [Fact]
    public void An_opener_needs_limits() => Assert.Throws<ArgumentNullException>(() => new PacketOpener(null!));

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_SequenceNumber")]
    private static extern void SetSequenceNumber(PacketOpener opener, uint value);

    private static PacketOpener Opener(PacketReference reference, int maxPacketLength = MaxPacketLength) =>
        Opener(reference.CreateCipher(), maxPacketLength);

    private static PacketOpener Opener(PacketCipher cipher, int maxPacketLength = MaxPacketLength)
    {
        var opener = new PacketOpener(new RemoteLimits { MaxPacketLength = maxPacketLength }, Peer);
        opener.ChangeKeys(cipher, restartSequence: false);
        return opener;
    }

    private static RemoteProtocolException Refused(PacketOpener opener, byte[] buffer)
    {
        long packets = opener.Packets;
        var refusal = Assert.Throws<RemoteProtocolException>(() => opener.TryOpen(buffer, out _, out _));
        Assert.Same(Peer, refusal.Endpoint);
        Assert.Equal(packets, opener.Packets);
        return refusal;
    }

    // A receive loop: it keeps what has arrived in one buffer, opens every packet that is whole and changes the keys at NEWKEYS.
    private sealed class Receiver(byte[][] packets, byte[][] payloads, PacketCipher[] ciphers, bool isStrict) : IDisposable
    {
        private readonly PacketOpener _opener = new(RemoteLimits.Default);
        private readonly byte[] _buffer = new byte[packets.Sum(packet => packet.Length)];
        private int _start;
        private int _filled;
        private int _changes;

        internal int Opened { get; private set; }

        internal void Take(ReadOnlySpan<byte> arrived)
        {
            arrived.CopyTo(_buffer.AsSpan(_filled));
            _filled += arrived.Length;
            int size;
            while (_opener.TryOpen(_buffer.AsSpan(_start.._filled), out ReadOnlySpan<byte> payload, out size))
            {
                Assert.Equal(payloads[Opened], payload.ToArray());
                Assert.Equal(packets[Opened].Length, size);
                if (payload[0] == SshMessage.NewKeys)
                {
                    _opener.ChangeKeys(ciphers[_changes++], isStrict);
                }

                _start += size;
                Opened++;
            }

            // The header first, then the packet to its last byte and nothing of the next one.
            bool isHeaderThere = _filled - _start >= 4;
            Assert.Equal(isHeaderThere ? packets[Opened].Length : 4, size);
        }

        public void Dispose()
        {
            _opener.Dispose();
            foreach (PacketCipher cipher in ciphers)
            {
                cipher.Dispose();
            }
        }
    }

    // A cipher of the shape that encrypt-and-MAC has, with an XOR for a cipher and one byte for a MAC.
    private sealed class FirstBlockCipher : PacketCipher
    {
        internal const int Header = 16;
        internal const int Tag = 1;

        internal List<int> Headers { get; } = [];

        internal override int HeaderSize => Header;

        internal override int BlockSize => 16;

        internal override bool CountsLengthField => true;

        internal override int TagSize => Tag;

        internal static byte[] Encrypt(byte[] plain)
        {
            byte[] packet = [.. plain, 0x77];
            Flip(packet.AsSpan(..^Tag));
            return packet;
        }

        internal override uint ReadLength(uint sequenceNumber, Span<byte> header)
        {
            Headers.Add(header.Length);
            Flip(header);
            return BinaryPrimitives.ReadUInt32BigEndian(header);
        }

        internal override bool TryOpen(uint sequenceNumber, Span<byte> packet)
        {
            Flip(packet[Header..^Tag]);
            return packet[^1] == 0x77;
        }

        internal override void Seal(uint sequenceNumber, Span<byte> packet) => throw new NotSupportedException();

        public override void Dispose() { }

        private static void Flip(Span<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                data[i] ^= 0x5A;
            }
        }
    }
}
