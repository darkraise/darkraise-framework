using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// Counter mode (RFC 4344 section 4) with the MAC of RFC 4253 section 6.4, or of RFC 6668: packet_length, padding_length, payload
// and padding are encrypted together, and behind them stands the HMAC over the sequence number and all of that in the clear.
public sealed class CtrEncryptAndMacPacketCipherTests
{
    // The reason codes of a DISCONNECT (RFC 4253 section 11.1).
    private const int ProtocolError = 2;
    private const int MacError = 5;

    private const int Block = 16;

    // Near the least that RemoteLimits takes, and a length that fills its last block.
    private const int MaxPacketLength = 35_004;

    private static readonly RemoteEndpoint Peer = new("peer.test", 22);

    public static TheoryData<string> Names => [.. Suite.All.Select(suite => suite.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_packet_is_the_one_that_OpenSSH_accepted(string name)
    {
        Suite suite = Suite.Of(name);
        using PacketCipher cipher = suite.Server().CreateCipher();
        for (int i = 0; i < suite.Reply.Length; i++)
        {
            byte[] packet = [.. Convert.FromHexString(suite.Reply[i]), .. new byte[suite.HashSize]];

            cipher.Seal(suite.FirstSequenceNumber + (uint)i, packet);

            Assert.Equal(suite.ReplyOnTheWire[i], Convert.ToHexStringLower(packet));
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void What_OpenSSH_sends_behind_its_NEWKEYS_opens(string name)
    {
        Suite suite = Suite.Of(name);
        using var opener = new PacketOpener(RemoteLimits.Default);
        foreach (byte number in new[] { SshMessage.KexInit, SshMessage.KexFirst, SshMessage.NewKeys })
        {
            Assert.True(opener.TryOpen(PacketReference.Frame([number, 0], padding: 9), out ReadOnlySpan<byte> clear, out _));
            Assert.Equal(number, clear[0]);
        }

        opener.ChangeKeys(suite.Client().CreateCipher(), suite.IsStrict);
        Assert.Equal(suite.FirstSequenceNumber, opener.SequenceNumber);
        byte[] sent = Convert.FromHexString(suite.Sent);

        Assert.True(opener.TryOpen(sent, out ReadOnlySpan<byte> payload, out int first));
        Assert.Equal(OpenSshCapture.ServiceRequest, payload);
        Assert.True(opener.TryOpen(sent.AsSpan(first), out payload, out int second));
        Assert.Equal(OpenSshCapture.LoginRequest, payload);
        Assert.Equal(sent.Length, first + second);
    }

    // Small packets and a full CHANNEL_DATA, so that the keystream, which goes on from packet to packet, is made more than once.
    // The sequence number wraps on the way.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_run_of_packets_is_the_one_of_the_reference(string name)
    {
        Suite suite = Suite.Of(name);
        var reference = new Reference(suite, seed: 2);
        using PacketCipher sender = reference.CreateCipher();
        using PacketCipher receiver = reference.CreateCipher();
        uint sequenceNumber = uint.MaxValue - 20;
        foreach (int length in (int[])[.. Enumerable.Range(0, 40).Select(i => 1 + (23 * i)), 32_777])
        {
            byte[] plain = Reference.Frame(PacketReference.Payload(length));
            byte[] expected = reference.Seal(sequenceNumber, plain);
            byte[] packet = [.. plain, .. new byte[suite.HashSize]];

            sender.Seal(sequenceNumber, packet);
            Assert.Equal(expected, packet);

            // The first block is open now, and nothing behind it was touched.
            Assert.Equal((uint)plain.Length - 4, receiver.ReadLength(sequenceNumber, packet.AsSpan(0, receiver.HeaderSize)));
            Assert.Equal([.. plain[..Block], .. expected[Block..]], packet);

            Assert.True(receiver.TryOpen(sequenceNumber, packet), $"{length} bytes");
            Assert.Equal([.. plain, .. expected[plain.Length..]], packet);
            sequenceNumber++;
        }
    }

    // NEWKEYS in the clear, two packets under the first keys, two under AES-GCM and one under the last keys, each pair with a
    // NEWKEYS at its end. They arrive at once, in two parts cut at every offset, and byte by byte.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_stream_cut_anywhere_opens_to_the_same_packets(string name)
    {
        Suite suite = Suite.Of(name);
        foreach (bool isStrict in new[] { false, true })
        {
            var first = new Reference(suite, seed: 110);
            var gcm = new PacketReference(PacketSuite.Of("aes256-gcm"), seed: 120);
            var last = new Reference(suite, seed: 130);
            byte[] newKeys = [SshMessage.NewKeys];
            byte[] data = PacketReference.Payload(17);
            Arrival[] arrivals =
            [
                new(PacketReference.Frame(newKeys, padding: 10), newKeys, Header: 4),
                new(first.Seal(isStrict ? 0u : 1u, Reference.Frame(data)), data, Header: Block),
                new(first.Seal(isStrict ? 1u : 2u, Reference.Frame(newKeys)), newKeys, Header: Block),
                new(gcm.Seal(0, gcm.Frame(data)), data, Header: 4),
                new(gcm.Seal(1, gcm.Frame(newKeys)), newKeys, Header: 4),
                new(last.Seal(isStrict ? 0u : 5u, Reference.Frame(data)), data, Header: Block),
            ];
            byte[] stream = [.. arrivals.SelectMany(arrival => arrival.Packet)];
            for (int cut = 0; cut <= stream.Length; cut++)
            {
                using Receiver receiver = NewReceiver();
                receiver.Take(cut);
                receiver.Take(stream.Length - cut);
                Assert.Equal(arrivals.Length, receiver.Opened);
            }

            using Receiver patient = NewReceiver();
            for (int i = 0; i < stream.Length; i++)
            {
                patient.Take(1);
            }

            Assert.Equal(arrivals.Length, patient.Opened);

            Receiver NewReceiver() =>
                new(stream, arrivals, [first.CreateCipher(), gcm.CreateCipher(), last.CreateCipher()], isStrict);
        }
    }

    // Every bit of a packet and of its MAC: in counter mode it is the same bit of the plaintext, so the length, the padding
    // length and the payload are all hit. Other bytes follow the packet, so that it is whole for any length the opener takes.
    // What the peer hears is one code, whatever was hit.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_flipped_bit_is_refused_with_one_code(string name)
    {
        Suite suite = Suite.Of(name);
        byte[] plain = Reference.Frame(PacketReference.Payload(20));
        byte[] packet = new Reference(suite, seed: 140).Seal(0, plain);
        byte[] behind = PacketReference.Bytes(141, MaxPacketLength + 100);
        for (int i = 0; i < 8 * packet.Length; i++)
        {
            byte[] buffer = [.. packet, .. behind];
            buffer[i / 8] ^= (byte)(1 << (i % 8));
            byte[] length = plain[..4];
            if (i < 32)
            {
                length[i / 8] ^= (byte)(1 << (i % 8));
            }

            using PacketOpener opener = Opener(new Reference(suite, seed: 140));

            RemoteProtocolException refusal = Refused(opener, buffer);

            Assert.True(refusal.CodeToSend == MacError, $"byte {i / 8}, bit {i % 8}: {refusal.Message}");
            bool isTooLong = BinaryPrimitives.ReadUInt32BigEndian(length) > MaxPacketLength;
            Assert.Equal(isTooLong ? nameof(RemoteLimits.MaxPacketLength) : null, refusal.Limit);
        }
    }

    // The opener sees the first block and nothing else: a length that it takes makes it ask for the packet, any other one ends
    // the connection before a buffer could grow for it. The least one is 12, a block with its length field.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_length_is_judged_by_the_first_block_alone(string name)
    {
        Suite suite = Suite.Of(name);
        uint[] lengths =
        [
            .. Enumerable.Range(0, 100).Select(length => (uint)length),
            .. Enumerable.Range(-40, 81).Select(offset => (uint)(MaxPacketLength + offset)),
            1u << 18,
            int.MaxValue,
            1u << 31,
            uint.MaxValue - 3,
            uint.MaxValue,
        ];
        foreach (uint length in lengths)
        {
            var reference = new Reference(suite, seed: 150);
            byte[] start = reference.Start(length);
            using PacketOpener opener = Opener(reference);
            Assert.False(opener.TryOpen(start.AsSpan(..^1), out _, out int asked));
            Assert.Equal(Block, asked);

            if (length is >= 12 and <= MaxPacketLength && (4 + length) % Block == 0)
            {
                Assert.False(opener.TryOpen(start, out _, out asked), $"a length of {length}");
                Assert.Equal(4 + length + (uint)suite.HashSize, (uint)asked);
            }
            else
            {
                RemoteProtocolException refusal = Refused(opener, start);
                Assert.Equal(MacError, refusal.CodeToSend);
                Assert.Equal(length > MaxPacketLength ? nameof(RemoteLimits.MaxPacketLength) : null, refusal.Limit);
            }
        }
    }

    // Where the MAC vouches for the packet, a padding that cannot be is a fault of the sender. Where it does not, nobody has
    // looked at the padding.
    [Theory]
    [MemberData(nameof(Names))]
    public void The_padding_counts_only_once_the_MAC_has_held(string name)
    {
        const int Length = 44;
        Suite suite = Suite.Of(name);
        foreach (int padding in new[] { 0, 1, 3, 4, 5, Length - 3, Length - 2, Length - 1, Length, Length + 1, 128, 255 })
        {
            byte[] plain = PacketReference.Frame(PacketReference.Payload(Length - 5), padding: 4);
            plain[4] = (byte)padding;
            byte[] packet = new Reference(suite, seed: 160).Seal(0, plain);
            byte[] forged = [.. packet];
            forged[^1] ^= 1;
            using PacketOpener opener = Opener(new Reference(suite, seed: 160));
            using PacketOpener another = Opener(new Reference(suite, seed: 160));

            Assert.Equal(MacError, Refused(another, forged).CodeToSend);
            if (padding is < 4 or > Length - 2)
            {
                Assert.Equal(ProtocolError, Refused(opener, packet).CodeToSend);
            }
            else
            {
                Assert.True(opener.TryOpen(packet, out ReadOnlySpan<byte> payload, out _), $"{padding} bytes of padding");
                Assert.Equal(plain.AsSpan(5..^padding), payload);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_message_number_0_is_refused(string name)
    {
        byte[] packet = new Reference(Suite.Of(name), seed: 170).Seal(0, Reference.Frame([0, 1, 2, 3]));
        using PacketOpener opener = Opener(new Reference(Suite.Of(name), seed: 170));

        Assert.Equal(ProtocolError, Refused(opener, packet).CodeToSend);
    }

    // It has to be decrypted before anyone can know that it was altered.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_refused_packet_is_wiped(string name)
    {
        var reference = new Reference(Suite.Of(name), seed: 180);
        byte[] plain = Reference.Frame(PacketReference.Payload(100));
        byte[] packet = reference.Seal(0, plain);
        packet[^1] ^= 1;
        byte[] forged = [.. packet];
        using PacketCipher cipher = reference.CreateCipher();

        cipher.ReadLength(0, forged.AsSpan(0, Block));
        Assert.False(cipher.TryOpen(0, forged));

        Assert.Equal([.. new byte[plain.Length], .. packet[plain.Length..]], forged);
    }

    // Whoever stands on the path can slip packets in before the first keys, so that the sequence numbers fit although the first
    // packets under the keys were cut out (CVE-2023-48795). The counter is out of step then.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_packet_out_of_its_place_is_refused(string name)
    {
        var reference = new Reference(Suite.Of(name), seed: 190);
        byte[] first = reference.Seal(0, Reference.Frame(PacketReference.Payload(20)));
        byte[] second = reference.Seal(1, Reference.Frame(PacketReference.Payload(20)));
        byte[] behind = PacketReference.Bytes(191, MaxPacketLength + 100);
        foreach (uint sequenceNumber in new[] { 0u, 1u })
        {
            using PacketOpener skipped = Opener(reference);
            SetSequenceNumber(skipped, sequenceNumber);

            Assert.Equal(MacError, Refused(skipped, [.. second, .. behind]).CodeToSend);
        }

        using PacketOpener repeated = Opener(reference);
        Assert.True(repeated.TryOpen([.. first], out _, out _));
        Assert.Equal(MacError, Refused(repeated, [.. first, .. behind]).CodeToSend);
    }

    // The block is counted from the length field on. A message that may hold a password hides its length in blocks of 64.
    [Theory]
    [MemberData(nameof(Names))]
    public void A_sealed_packet_fills_its_blocks_with_the_length_field(string name)
    {
        Suite suite = Suite.Of(name);
        var reference = new Reference(suite, seed: 200);
        using var sealer = new PacketSealer();
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        int most = 0;
        for (int length = 1; length <= 130; length++)
        {
            foreach (byte number in new[] { SshMessage.ChannelData, SshMessage.UserAuthRequest, SshMessage.UserAuthInfoResponse })
            {
                byte[] payload = [number, .. PacketReference.Bytes(length, length - 1)];
                byte[] packet = new byte[payload.Length + PacketSealer.MaxOverhead];
                payload.CopyTo(packet, PacketSealer.PayloadOffset);

                int size = sealer.Seal(packet, length);

                byte[] plain = reference.Open(sealer.SequenceNumber - 1, packet);
                int block = number == SshMessage.ChannelData ? Block : 64;
                Assert.Equal(payload, PacketReference.PayloadOf(plain));
                Assert.Equal(plain.Length + suite.HashSize, size);
                Assert.True(plain.Length % block == 0, $"message {number} of {length} bytes: a packet of {plain.Length}");
                Assert.InRange((int)plain[4], 4, block + 3);
                most = Math.Max(most, size - length);
            }
        }

        // The constant holds for the longest MAC, which has 64 bytes.
        Assert.Equal(PacketSealer.MaxOverhead - 64 + suite.HashSize, most);
    }

    // Both halves of a direction, with a keystroke and a full CHANNEL_DATA.
    [Theory]
    [MemberData(nameof(Names))]
    public void Sealing_and_opening_allocate_nothing(string name)
    {
        var reference = new Reference(Suite.Of(name), seed: 210);
        using var sealer = new PacketSealer();
        using var opener = new PacketOpener(RemoteLimits.Default);
        sealer.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        opener.ChangeKeys(reference.CreateCipher(), restartSequence: false);
        byte[] packet = new byte[32_777 + PacketSealer.MaxOverhead];
        packet[PacketSealer.PayloadOffset] = SshMessage.ChannelData;
        Exchange(32_777, 2);
        Exchange(10, 200);

        long allocated = AllocatedBytes.Of(() =>
        {
            Exchange(32_777, 2);
            Exchange(10, 200);
        });

        Assert.Equal(0, allocated);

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

    [Theory]
    [MemberData(nameof(Names))]
    public void A_disposed_cipher_works_no_more(string name)
    {
        var reference = new Reference(Suite.Of(name), seed: 220);
        PacketCipher cipher = reference.CreateCipher();
        byte[] packet = reference.Seal(0, Reference.Frame(PacketReference.Payload(5)));

        cipher.Dispose();
        cipher.Dispose();

        Assert.Throws<ObjectDisposedException>(() => cipher.ReadLength(0, packet.AsSpan(0, Block)));
        Assert.Throws<ObjectDisposedException>(() => cipher.TryOpen(0, packet));
        Assert.Throws<ObjectDisposedException>(() => cipher.Seal(0, packet));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_SequenceNumber")]
    private static extern void SetSequenceNumber(PacketOpener opener, uint value);

    private static PacketOpener Opener(Reference reference)
    {
        var opener = new PacketOpener(new RemoteLimits { MaxPacketLength = MaxPacketLength }, Peer);
        opener.ChangeKeys(reference.CreateCipher(), restartSequence: false);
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

    // A packet on the wire, what it carries, and how many of its bytes show its length.
    private sealed record Arrival(byte[] Packet, byte[] Payload, int Header);

    // A receive loop. It reads the stream into a buffer, where what is left of the last read moves to the front first, opens
    // every packet that is whole and changes the keys at NEWKEYS. After each call it checks what the opener asks for, and that
    // the bytes behind the packet are as they came, because they may stand under other keys.
    private sealed class Receiver(byte[] stream, Arrival[] arrivals, PacketCipher[] ciphers, bool isStrict) : IDisposable
    {
        private readonly PacketOpener _opener = new(RemoteLimits.Default);
        private readonly byte[] _buffer = new byte[stream.Length];
        private int _start;
        private int _held;
        private int _read;
        private int _changes;

        internal int Opened { get; private set; }

        internal void Take(int count)
        {
            _buffer.AsSpan(_start, _held).CopyTo(_buffer);
            _start = 0;
            stream.AsSpan(_read, count).CopyTo(_buffer.AsSpan(_held));
            _read += count;
            _held += count;
            while (Opened < arrivals.Length)
            {
                (byte[] packet, byte[] expected, int header) = arrivals[Opened];
                Span<byte> received = _buffer.AsSpan(_start, _held);
                bool isOpen = _opener.TryOpen(received, out ReadOnlySpan<byte> payload, out int size);

                ReadOnlySpan<byte> behind = received[Math.Min(packet.Length, _held)..];
                Assert.Equal(stream.AsSpan(_read - behind.Length, behind.Length).ToArray(), behind);
                Assert.Equal(_held < header ? header : packet.Length, size);
                Assert.Equal(_held >= packet.Length, isOpen);
                if (!isOpen)
                {
                    return;
                }

                Assert.Equal(expected, payload);
                if (payload[0] == SshMessage.NewKeys)
                {
                    _opener.ChangeKeys(ciphers[_changes++], isStrict);
                }

                _start += size;
                _held -= size;
                Opened++;
            }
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

    // One direction under one set of keys, worked out from the RFCs with the block cipher and the HMAC that .NET has.
    private sealed class Reference(Suite suite, byte[] key, byte[] counter, byte[] macKey)
    {
        // The blocks that went under these keys: all packets have one keystream.
        private UInt128 _blocks;

        internal Reference(Suite suite, int seed)
            : this(
                suite,
                PacketReference.Bytes(seed, suite.KeySize),
                PacketReference.Bytes(seed + 1, Block),
                PacketReference.Bytes(seed + 2, suite.HashSize)
            ) { }

        // A packet in the clear, without a MAC, with the least padding of 4 bytes or more that fills its last block.
        internal static byte[] Frame(byte[] payload)
        {
            int padding = 4;
            while ((5 + payload.Length + padding) % Block != 0)
            {
                padding++;
            }

            return PacketReference.Frame(payload, padding);
        }

        // The cipher under test with the same keys, before its first packet.
        internal PacketCipher CreateCipher() => PacketCipher.Create(suite.Cipher, suite.Mac, key, counter, macKey);

        // The first block of a packet of that length, as it goes over the wire.
        internal byte[] Start(uint length)
        {
            byte[] block = PacketReference.Bytes(Block, Block);
            BinaryPrimitives.WriteUInt32BigEndian(block, length);
            return Crypt(block);
        }

        // A packet as it goes over the wire, out of the one in the clear.
        internal byte[] Seal(uint sequenceNumber, byte[] plain)
        {
            byte[] numbered = [0, 0, 0, 0, .. plain];
            BinaryPrimitives.WriteUInt32BigEndian(numbered, sequenceNumber);
            byte[] wire = [.. Crypt(plain), .. CryptographicOperations.HmacData(suite.Hash, macKey, numbered)];
            _blocks += (uint)(plain.Length / Block);
            return wire;
        }

        // The packet at the start of the buffer, in the clear. It is sealed once more and has to come out the same, MAC included.
        internal byte[] Open(uint sequenceNumber, byte[] buffer)
        {
            int end = 4 + BinaryPrimitives.ReadInt32BigEndian(Crypt(buffer[..Block]));
            byte[] plain = Crypt(buffer[..end]);
            Assert.Equal(buffer[..(end + suite.HashSize)], Seal(sequenceNumber, plain));
            return plain;
        }

        // SP 800-38A section 6.5: the encrypted counters, XORed with the data. Encrypts and decrypts.
        private byte[] Crypt(byte[] data)
        {
            byte[] counters = new byte[data.Length];
            UInt128 next = BinaryPrimitives.ReadUInt128BigEndian(counter) + _blocks;
            for (int at = 0; at < counters.Length; at += Block)
            {
                BinaryPrimitives.WriteUInt128BigEndian(counters.AsSpan(at), next++);
            }

            using Aes aes = Aes.Create();
            aes.Key = key;
            byte[] keystream = aes.EncryptEcb(counters, PaddingMode.None);
            byte[] crypted = new byte[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                crypted[i] = (byte)(data[i] ^ keystream[i]);
            }

            return crypted;
        }
    }

    // A pair of cipher and MAC with its numbers (RFC 4253 section 6.4, RFC 6668 section 2), and the start of one connection under
    // it, whose keys served nothing else. The client of OpenSSH 10.6p2 talked over loopback to a server written in Python on
    // OpenSSL. Sent holds the first two packets of the client behind its NEWKEYS. The client accepted the first two of the
    // server, which stand in Reply in the clear and in ReplyOnTheWire as they were sent.
    private sealed record Suite(
        string Name,
        SshCipherAlgorithm Cipher,
        SshMacAlgorithm Mac,
        int KeySize,
        HashAlgorithmName Hash,
        int HashSize,
        bool IsStrict,
        string Key,
        string Iv,
        string MacKey,
        string Sent,
        string ReplyKey,
        string ReplyIv,
        string ReplyMacKey,
        string[] Reply,
        string[] ReplyOnTheWire
    )
    {
        internal static readonly Suite[] All =
        [
            new(
                "aes256-ctr hmac-sha1",
                SshCipherAlgorithm.Aes256Ctr,
                SshMacAlgorithm.HmacSha1,
                KeySize: 32,
                HashAlgorithmName.SHA1,
                HashSize: 20,
                IsStrict: false,
                Key: "e43c8fe7a73780b8879ca10645987df59b9adb96b138c01afe427058396e3f48",
                Iv: "50ed3e6eb419f3498bd06daf88d1d64e",
                MacKey: "26391536f4dfed2f64a58371dfa169370b23c5f6",
                Sent: "d2cd0ecb1452a42d8a8e5273f620791ce0b56a8511a737491b6b154c81da8330ddc24331b72772f3928c51c5372459f5"
                    + "31a16ccc451bdb50e4426c6797e80781b5023ab632c55ebb1572f5e0705386d72df322808c71a7cbfbfd78974287fc6e"
                    + "7188eda2a060b11238eee1bae6d98f57b75eacbc8e9e5ce0",
                ReplyKey: "caceb3563695929bbe2f87dc7952ea3438d537034cccd61b1ad8aeccda1ab553",
                ReplyIv: "4f9d863532b83f8f4fc7aefb50a0a55c",
                ReplyMacKey: "eee08f5624981a8097f1bea611f57523d31e3308",
                Reply: ["0000001c0a060000000c7373682d75736572617574685e300706d55fb8eafd07", "0000000c0a347088b0c51b9bcc16d5c8"],
                ReplyOnTheWire:
                [
                    "583c6088d477f62a2b6ccb7c6805d5fac4ff4eb54951aad054d4c265d30d6155ffa475da329ac1bf6d43ffe6808dd9c7"
                        + "8c75344e",
                    "a9f077281fee392b283b97c0e96060640cd7311460f7be162594fe910e0f506a5924cc5c",
                ]
            ),
            new(
                "aes128-ctr hmac-sha2-256",
                SshCipherAlgorithm.Aes128Ctr,
                SshMacAlgorithm.HmacSha256,
                KeySize: 16,
                HashAlgorithmName.SHA256,
                HashSize: 32,
                IsStrict: true,
                Key: "a2a5b78593ebd053d3c30114b1b7faea",
                Iv: "1f882f24668a3f9e516e1f7f9a99fa79",
                MacKey: "313d0e807266217a241c4d9f800dbd9de56456c99d4d6cec8651241016bc7397",
                Sent: "e0a07167e05b777b9d50f9d565fe91246a6c020e25963423d9bd3deaa06d8228a6b733aedf583f9d3abba19182f8fee3"
                    + "4839398b376b1c824fcb0e1972d0e38a264358fdfcf0d5bc31167f4e48662c3c1a1ee5cb46f2574fe94a8657a1c01041"
                    + "935e8234d63de28f52f9bc2f1e2a5d4540ca88909ebe2f48859e58dff9dd6a574a692dac910045dba284dccdb4e51e57",
                ReplyKey: "4088649dc8d88ad9c863b002e94b05e1",
                ReplyIv: "1cb198f2a4e73c5a8531949c2796b776",
                ReplyMacKey: "00edc6ca9a9200e403cd15197913983b8e53d7d438cc0bfcfb7553d78fd7aea1",
                Reply: ["0000001c0a060000000c7373682d7573657261757468d13d3a20cb816996d604", "0000000c0a34daa97b9c5e09101879e0"],
                ReplyOnTheWire:
                [
                    "f89f311e3c8fef3c5d2ee69fd452c201b8347f457405aa57c8818ab967b05b7e2de8f84f08321e2e5326b3c6f2481ec9"
                        + "5042b22c4910c78aa467f9e3863bbf12",
                    "1c8ea4b385bf135d129ca6e82919a75565ce1e71400a2b59c1e869f817e34e1b8041b456f9c7b7ef58a8fee41da0c5b7",
                ]
            ),
            new(
                "aes256-ctr hmac-sha2-512",
                SshCipherAlgorithm.Aes256Ctr,
                SshMacAlgorithm.HmacSha512,
                KeySize: 32,
                HashAlgorithmName.SHA512,
                HashSize: 64,
                IsStrict: false,
                Key: "142294b0f5bf2a8df74b5b811a9b9358e8bd2b86c5e4e97cd3ce327161988456",
                Iv: "62a00d49cad5903107128a8f49d00a2e",
                MacKey: "6846aa0f29677c5486c25b9452ba95e8d1e83030d7ee2ea2f9c59f5f31d4e8f91fba5af1c1f6ab97871435f6a1b9bd6f"
                    + "9809289112bb046f49fbf988fd48c19b",
                Sent: "320dc8a7fa9507a909b4385e075fcc847822019ff1b584ba1a3a04c6fe99ff99c814e6a304fc33d4c02ab08139c7d396"
                    + "b1c76a0da3ebb2e61e9a9a5eca13b61542697e84b53820b2ce6573968de75b0d6c772382ae61f7af7aabb381b5737307"
                    + "e1501c13cd06e8cc211564a2bdd872b80a178bdca7f7f04afb69ba83e31418fed0caf858e9f83ddee2d2f29ef926846b"
                    + "459d196534d9194e7de056ea7458c4caa1bc5b0c5d49f4a4ea1968dbf640a71b8aaadbe6597c96152e20c1cf3e8339a0"
                    + "7d7fc2a44b40d00d1f8cdf78c33d8b2a",
                ReplyKey: "96d95c263b2b1c8bbc9d6b692b6dffff3b6cfe3c779eaca1ecdbd4d1a94392e8",
                ReplyIv: "75e52ddf4a21cb76c93c07048bd9bc2e",
                ReplyMacKey: "4d9396b961610baf1570793b1875860d01951c124c50e4893ed06f343a11ee71028a036f4527f8cbd4e188c7cd138632"
                    + "65e7f463b3fac47f106d66a2a695f10f",
                Reply: ["0000001c0a060000000c7373682d7573657261757468a039c3face6b88482f94", "0000000c0a347a0e84729186b9e7eb94"],
                ReplyOnTheWire:
                [
                    "70ac8828d93593d560dab41214420d15ba733c9453d426afc2b1dcd698b700f22e4b719427104975f5a163770061da4b"
                        + "f0b95e35ac79e10d6f1a2321e4763f70bb22d93ff091802441741bf15bf803c1ff7877999900e2060296a863378de495",
                    "7cf0b280e33261dbbf878d3e65e4960ea6d1904145fa0c76ff0bf8daaae8f0acdd90619464b60d2bf8b26ce924b92f0a"
                        + "72a082a7374150a874bce2d4c6b83854380365314e1515eb7174af557fcc587a",
                ]
            ),
        ];

        // Three packets came before in the clear, KEXINIT, the key exchange message and NEWKEYS; strict key exchange forgets
        // them.
        internal uint FirstSequenceNumber => IsStrict ? 0u : 3u;

        internal static Suite Of(string name) => All.Single(suite => suite.Name == name);

        internal Reference Client() =>
            new(this, Convert.FromHexString(Key), Convert.FromHexString(Iv), Convert.FromHexString(MacKey));

        internal Reference Server() =>
            new(this, Convert.FromHexString(ReplyKey), Convert.FromHexString(ReplyIv), Convert.FromHexString(ReplyMacKey));
    }
}
