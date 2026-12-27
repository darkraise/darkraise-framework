using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class PacketReferenceTests
{
    [Theory]
    [MemberData(nameof(OpenSshCapture.Names), MemberType = typeof(OpenSshCapture))]
    public void The_reference_makes_and_opens_the_packets_of_OpenSSH(string name)
    {
        OpenSshCapture capture = OpenSshCapture.Of(name);
        uint sequenceNumber = capture.FirstSequenceNumber;

        PacketReference client = capture.Client();
        byte[] sent = Convert.FromHexString(capture.Sent);
        byte[] first = client.Open(sequenceNumber, sent);
        byte[] second = client.Open(sequenceNumber + 1, sent.AsSpan(first.Length + capture.TagSize));
        Assert.Equal(OpenSshCapture.ServiceRequest, PacketReference.PayloadOf(first));
        Assert.Equal(OpenSshCapture.LoginRequest, PacketReference.PayloadOf(second));
        Assert.Equal(sent.Length, first.Length + second.Length + (2 * capture.TagSize));

        PacketReference server = capture.Server();
        for (int i = 0; i < capture.Reply.Length; i++)
        {
            byte[] wire = server.Seal(sequenceNumber + (uint)i, Convert.FromHexString(capture.Reply[i]));
            Assert.Equal(capture.ReplyOnTheWire[i], Convert.ToHexStringLower(wire));
        }
    }
}

// The ways to protect the packets of one direction, with the numbers their specifications give them: RFC 4253 section 6 for the
// clear, RFC 5647 for AES-GCM, draft-ietf-sshm-chacha20-poly1305 for ChaCha20, and for counter mode under an encrypt-then-MAC
// code RFC 4344 with section 1.5 of OpenSSH's PROTOCOL.
internal sealed record PacketSuite(
    string Name,
    SshCipherAlgorithm? Cipher,
    SshMacAlgorithm? Mac,
    int KeySize,
    int IvSize,
    int MacKeySize,
    int BlockSize,
    bool CountsLengthField,
    int TagSize
)
{
    private static readonly PacketSuite[] All =
    [
        new("clear", null, null, 0, 0, 0, 8, true, 0),
        new("aes256-gcm", SshCipherAlgorithm.Aes256Gcm, null, 32, 12, 0, 16, false, 16),
        new("aes128-gcm", SshCipherAlgorithm.Aes128Gcm, null, 16, 12, 0, 16, false, 16),
        new("chacha20-poly1305", SshCipherAlgorithm.ChaCha20Poly1305, null, 64, 0, 0, 8, false, 16),
        new("aes256-ctr sha2-512-etm", SshCipherAlgorithm.Aes256Ctr, SshMacAlgorithm.HmacSha512Etm, 32, 16, 64, 16, false, 64),
        new("aes256-ctr sha2-256-etm", SshCipherAlgorithm.Aes256Ctr, SshMacAlgorithm.HmacSha256Etm, 32, 16, 32, 16, false, 32),
        new("aes128-ctr sha2-512-etm", SshCipherAlgorithm.Aes128Ctr, SshMacAlgorithm.HmacSha512Etm, 16, 16, 64, 16, false, 64),
        new("aes128-ctr sha2-256-etm", SshCipherAlgorithm.Aes128Ctr, SshMacAlgorithm.HmacSha256Etm, 16, 16, 32, 16, false, 32),
    ];

    public static TheoryData<string> Names => [.. All.Select(suite => suite.Name)];

    // Without the clear, which has no keys and no tag.
    public static TheoryData<string> Encrypted => [.. All.Skip(1).Select(suite => suite.Name)];

    internal static PacketSuite Of(string name) => All.Single(suite => suite.Name == name);
}

// One direction under one set of keys, worked out from the specifications with what .NET has, so that nothing under test has a
// part in an expected value. ChaCha20 and Poly1305 are written out, because .NET has them only as the standard's AEAD.
internal sealed class PacketReference(PacketSuite suite, byte[] key, byte[] iv, byte[] macKey)
{
    private const int LengthSize = 4;

    // What went under these keys: AES-GCM counts the packets in its nonce, and counter mode has one keystream for all of them.
    private ulong _packets;
    private UInt128 _blocks;

    internal PacketReference(PacketSuite suite, int seed)
        : this(suite, Bytes(seed, suite.KeySize), Bytes(seed + 1, suite.IvSize), Bytes(seed + 2, suite.MacKeySize)) { }

    internal static byte[] Bytes(int seed, int length)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // CHANNEL_DATA by its number, which gets no padding beyond the block.
    internal static byte[] Payload(int length)
    {
        byte[] payload = Bytes(length, length);
        payload[0] = SshMessage.ChannelData;
        return payload;
    }

    // A packet in the clear, without a tag: packet_length, padding_length, payload and padding.
    internal static byte[] Frame(byte[] payload, int padding)
    {
        byte[] plain = [0, 0, 0, 0, (byte)padding, .. payload, .. Bytes(padding, padding)];
        BinaryPrimitives.WriteInt32BigEndian(plain, plain.Length - LengthSize);
        return plain;
    }

    internal static byte[] PayloadOf(byte[] plain) => plain[(LengthSize + 1)..^plain[LengthSize]];

    // The cipher under test with the same keys, before its first packet.
    internal PacketCipher CreateCipher() =>
        suite.Cipher is { } cipher ? PacketCipher.Create(cipher, suite.Mac, key, iv, macKey) : PacketCipher.Clear();

    internal byte[] Frame(byte[] payload) => Frame(payload, LeastPadding(payload.Length, suite.BlockSize));

    // The least padding of 4 bytes or more with which the packet, counted as the suite does, is a multiple of the block.
    internal int LeastPadding(int payloadLength, int block)
    {
        int padding = 4;
        while (((suite.CountsLengthField ? LengthSize : 0) + 1 + payloadLength + padding) % block != 0)
        {
            padding++;
        }

        return padding;
    }

    // packet_length alone, as it goes over the wire.
    internal byte[] Header(uint sequenceNumber, uint length)
    {
        byte[] header = new byte[LengthSize];
        BinaryPrimitives.WriteUInt32BigEndian(header, length);
        CryptLength(sequenceNumber, header);
        return header;
    }

    // A packet as it goes over the wire, out of the one in the clear.
    internal byte[] Seal(uint sequenceNumber, byte[] plain)
    {
        byte[] wire = [.. plain, .. new byte[suite.TagSize]];
        Span<byte> packet = wire.AsSpan(0, plain.Length);
        Span<byte> tag = wire.AsSpan(plain.Length);
        if (IsGcm)
        {
            using var aes = new AesGcm(key, suite.TagSize);
            aes.Encrypt(Nonce(), plain.AsSpan(LengthSize), packet[LengthSize..], tag, plain.AsSpan(0, LengthSize));
        }
        else
        {
            Crypt(sequenceNumber, packet);
            Tag(sequenceNumber, packet).CopyTo(tag);
        }

        _packets++;
        _blocks += (uint)((plain.Length - LengthSize) / 16);
        return wire;
    }

    // The packet at the start of the buffer, in the clear. It is sealed once more and has to come out the same, tag included.
    internal byte[] Open(uint sequenceNumber, ReadOnlySpan<byte> buffer)
    {
        byte[] length = buffer[..LengthSize].ToArray();
        CryptLength(sequenceNumber, length);
        int end = LengthSize + BinaryPrimitives.ReadInt32BigEndian(length);
        byte[] wire = buffer[..(end + suite.TagSize)].ToArray();
        byte[] plain = wire[..end];
        if (IsGcm)
        {
            using var aes = new AesGcm(key, suite.TagSize);
            aes.Decrypt(Nonce(), wire.AsSpan(LengthSize..end), wire.AsSpan(end), plain.AsSpan(LengthSize), length);
        }
        else
        {
            Crypt(sequenceNumber, plain);
        }

        Assert.Equal(wire, Seal(sequenceNumber, plain));
        return plain;
    }

    private bool IsGcm => suite.Cipher is SshCipherAlgorithm.Aes256Gcm or SshCipherAlgorithm.Aes128Gcm;

    // RFC 5647 section 7.1.
    private byte[] Nonce()
    {
        byte[] nonce = [.. iv];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), BinaryPrimitives.ReadUInt64BigEndian(nonce.AsSpan(4)) + _packets);
        return nonce;
    }

    private void CryptLength(uint sequenceNumber, Span<byte> length)
    {
        if (suite.Cipher == SshCipherAlgorithm.ChaCha20Poly1305)
        {
            Xor(length, ChaCha20(key.AsSpan(32), sequenceNumber, 0, length.Length));
        }
    }

    // Encrypts or decrypts, which is the same for a keystream.
    private void Crypt(uint sequenceNumber, Span<byte> packet)
    {
        CryptLength(sequenceNumber, packet[..LengthSize]);
        Span<byte> rest = packet[LengthSize..];
        if (suite.Cipher == SshCipherAlgorithm.ChaCha20Poly1305)
        {
            Xor(rest, ChaCha20(key.AsSpan(0, 32), sequenceNumber, 1, rest.Length));
        }
        else if (suite.Cipher is not null)
        {
            Xor(rest, CounterMode(rest.Length));
        }
    }

    private byte[] Tag(uint sequenceNumber, ReadOnlySpan<byte> packet)
    {
        byte[] numbered = [0, 0, 0, 0, .. packet];
        BinaryPrimitives.WriteUInt32BigEndian(numbered, sequenceNumber);
        return suite switch
        {
            { Cipher: SshCipherAlgorithm.ChaCha20Poly1305 } => Poly1305(
                ChaCha20(key.AsSpan(0, 32), sequenceNumber, 0, 32),
                packet
            ),
            { Mac: SshMacAlgorithm.HmacSha512Etm } => HMACSHA512.HashData(macKey, numbered),
            { Mac: SshMacAlgorithm.HmacSha256Etm } => HMACSHA256.HashData(macKey, numbered),
            _ => [],
        };
    }

    // SP 800-38A section 6.5: the encrypted counters.
    private byte[] CounterMode(int length)
    {
        byte[] counters = new byte[length];
        UInt128 counter = BinaryPrimitives.ReadUInt128BigEndian(iv) + _blocks;
        for (int at = 0; at < length; at += 16)
        {
            BinaryPrimitives.WriteUInt128BigEndian(counters.AsSpan(at), counter++);
        }

        using Aes aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptEcb(counters, PaddingMode.None);
    }

    private static void Xor(Span<byte> data, byte[] keystream)
    {
        for (int i = 0; i < data.Length; i++)
        {
            data[i] ^= keystream[i];
        }
    }

    // RFC 8439 section 2.3, with a counter and a nonce of 64 bits each. The nonce is the sequence number in big-endian order.
    private static byte[] ChaCha20(ReadOnlySpan<byte> key, uint sequenceNumber, ulong block, int length)
    {
        byte[] bytes = [.. "expand 32-byte k"u8, .. key, .. new byte[16]];
        BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(56), sequenceNumber);
        byte[] keystream = new byte[length + 64];
        for (int at = 0; at < length; at += 64)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(48), block++);
            uint[] state = new uint[16];
            for (int i = 0; i < 16; i++)
            {
                state[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4 * i));
            }

            uint[] x = [.. state];
            for (int doubleRound = 0; doubleRound < 10; doubleRound++)
            {
                QuarterRound(x, 0, 4, 8, 12);
                QuarterRound(x, 1, 5, 9, 13);
                QuarterRound(x, 2, 6, 10, 14);
                QuarterRound(x, 3, 7, 11, 15);
                QuarterRound(x, 0, 5, 10, 15);
                QuarterRound(x, 1, 6, 11, 12);
                QuarterRound(x, 2, 7, 8, 13);
                QuarterRound(x, 3, 4, 9, 14);
            }

            for (int i = 0; i < 16; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(keystream.AsSpan(at + (4 * i)), x[i] + state[i]);
            }
        }

        return keystream;
    }

    private static void QuarterRound(uint[] x, int a, int b, int c, int d)
    {
        x[a] += x[b];
        x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 16);
        x[c] += x[d];
        x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 12);
        x[a] += x[b];
        x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 8);
        x[c] += x[d];
        x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 7);
    }

    // RFC 8439 section 2.5, in whole numbers.
    private static byte[] Poly1305(byte[] key, ReadOnlySpan<byte> message)
    {
        BigInteger prime = (BigInteger.One << 130) - 5;
        BigInteger r = BinaryPrimitives.ReadUInt128LittleEndian(key) & new UInt128(0x0ffffffc0ffffffc, 0x0ffffffc0fffffff);
        BigInteger s = BinaryPrimitives.ReadUInt128LittleEndian(key.AsSpan(16));
        BigInteger sum = BigInteger.Zero;
        for (int at = 0; at < message.Length; at += 16)
        {
            ReadOnlySpan<byte> block = message[at..Math.Min(at + 16, message.Length)];
            sum = (sum + new BigInteger(block, isUnsigned: true) + (BigInteger.One << (8 * block.Length))) * r % prime;
        }

        byte[] tag = new byte[16];
        BinaryPrimitives.WriteUInt128LittleEndian(tag, (UInt128)((sum + s) % (BigInteger.One << 128)));
        return tag;
    }
}

// The start of one connection for each cipher, with the keys of both directions, which served nothing else. The client of OpenSSH
// 10.6p2 talked over loopback to a server written in Python on OpenSSL. Sent holds the first two packets of the client behind
// its NEWKEYS. The client accepted the first two of the server, which stand in Reply in the clear and in ReplyOnTheWire as they
// were sent.
internal sealed record OpenSshCapture(
    string Suite,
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
    // The client's SERVICE_REQUEST and its USERAUTH_REQUEST for the user "t" with the method "none".
    internal static readonly byte[] ServiceRequest = [SshMessage.ServiceRequest, 0, 0, 0, 12, .. "ssh-userauth"u8];
    internal static readonly byte[] LoginRequest =
    [
        SshMessage.UserAuthRequest,
        .. "\0\0\0\u0001t"u8,
        .. "\0\0\0\u000essh-connection"u8,
        .. "\0\0\0\u0004none"u8,
    ];

    private static readonly OpenSshCapture[] All =
    [
        new(
            "aes256-gcm",
            IsStrict: false,
            Key: "6451de3b1a1bb9643bcddf266874fb2ae7eb4f62be4c14e0d528a18f67a9f6c4",
            Iv: "7fb1c0737e09a273202b4031",
            MacKey: "",
            Sent: "000000203d629e95a409f857aaf3b2e0705b8d95c3adabc5b86e2c5e221c318058ab05f3e1f90e51d494a340f57770a6"
                + "beaf026b000000307823a78fd4fd347c3f42ad184728d58ef69a38bf30cf3abd51cfd700b71dfc5fae19b13cdd6db1fa"
                + "ea20bbd566c8a04c39e207fde944f2b27fc3da6c18bd83f2",
            ReplyKey: "f36ce42befefe2113cc436ef855f86f4beb5d9777669f3060685abc9ba24707c",
            ReplyIv: "2795d4e93804fb3f806ff0a9",
            ReplyMacKey: "",
            Reply:
            [
                "000000200e060000000c7373682d7573657261757468098ce8c15a839429aff22127f558",
                "000000100e34c1d2a907791762f323381b9facd8",
            ],
            ReplyOnTheWire:
            [
                "00000020232189ee6c0e949de9ddae267ab3f15a04d7ff0db0923f64db8695224e03afcf7d0cb4c9a2d2f79f69eac17a2a5b5b19",
                "00000010723116687996355a96108d6bc8c883d98ff96638c789a39eed61de8d7fa1dacd",
            ]
        ),
        new(
            "aes128-gcm",
            IsStrict: true,
            Key: "4323cc68146d9d652641a9493fd6a107",
            Iv: "2798443c6e137cc051440411",
            MacKey: "",
            Sent: "000000202c05c5386614cf26dfa94807c4c836e31e8b9673a326c2b523341534cd470daca7fd0763afc6c5e4617e93ab"
                + "39a6f6b400000030c975339533461c4f1e97f3152a7925540ebc069a71888ba77dccdaa5ea7141629a962d87e17276e0"
                + "9ce389528295897a31be18fe35b2d0dda814ed5f076d2b05",
            ReplyKey: "936e957fd18a28983082413c62e4cc95",
            ReplyIv: "69be849806e277e9e187c751",
            ReplyMacKey: "",
            Reply:
            [
                "000000200e060000000c7373682d75736572617574682f02c8caa122fc848819112159d4",
                "000000100e3488caa9a28af2459ec50cdb1f1990",
            ],
            ReplyOnTheWire:
            [
                "000000208b59cd00f244c04dfcdf9621f1dfee24505d969a77dcb7bd9ec068e3e8d75d411accd52930b0f298db5a3d145b969503",
                "00000010ae2c530cff93ef36559f5d29eddee50285b09b09d011fbd9f71bb944eb113b9f",
            ]
        ),
        new(
            "chacha20-poly1305",
            IsStrict: true,
            Key: "96acf3488720d655ab4bc90926031b902c54180ea9e097163a7fd124f1d8de227915e4ce8403611696a7609051f90c6f"
                + "803a7dc22352ed8bc215734c2f902958",
            Iv: "",
            MacKey: "",
            Sent: "2c8552c04ae584836f8e5d46adcf7bf8b894d7d7eec096e5e6f8796fdccb8510d846f50bc1d077e8679929690f65f726"
                + "bfb065e59933e347a07a51cbc95fb080b6115e52f42606a34e0a6fbe644b2ee9018658f60afde76da7874db332930647"
                + "04dbeae52f0d3aaa",
            ReplyKey: "00a18d93d0a969225917caf947448ec0af431af49ad0ca4298474c71e227075620255e48f2482d1c022c822a20ccc9f6"
                + "2f5535515b928a290ff45a8ebf2bca50",
            ReplyIv: "",
            ReplyMacKey: "",
            Reply: ["0000001806060000000c7373682d7573657261757468ef482d82bd57", "0000000806348d382cf8d01e"],
            ReplyOnTheWire:
            [
                "13dbc33b1e024ed8507c663cca6d9db83c889adc1f50da940094f8d22ef425faf8ab8e8add82037924a2c828",
                "260ab9cda9e63b70598eebd41b63537cc1b2ce21ceeb6c2040d8dcdc",
            ]
        ),
        new(
            "aes256-ctr sha2-512-etm",
            IsStrict: false,
            Key: "122f6b861c8e1456797e8eaeac2b66d650e957f995cb151af47cffa6e4725987",
            Iv: "a4fe159b28410390f74bd5f752fc3027",
            MacKey: "387b924f2dfa7fe99b4860ebaad62b4b078d6e891d5c69e29c02f56ed4759adb7ed09ffe428411060dc9af6d59b5fd07"
                + "9feb24a14dd08959e8e410303e5ffd9f",
            Sent: "00000020a49091ff86d373fed73d65825fb50648844f348bcd4edd66f1ca0062f2161101171d8eae0926fa9ed4166b78"
                + "89ed37c2f504fe9385aceed1c0b6024dd17493ce9c8b7077c2fe1e177ee21b722d8dbb254e10d9416ff175f77abae7c2"
                + "6c144c7f0000003079e52e2b9e2ab3aa66d6ae0e588c8ebb97e74bd257768b1f6c5ece8b148df3f1f2289c40f60e99af"
                + "a3335bfc851fcd47129bd90db247bd6fc3831a0cd223a2cf4b9365cd4ba162200333060ff87098da9f3d5bc5b102ced1"
                + "bf4473519afaffadf3261faf610b8a6a638e9897448e4837",
            ReplyKey: "cee4ce6edadfc3451992a3f567341b385e290bca6a936cb2c4b4df9d201e9330",
            ReplyIv: "d2466ba9cce5c154802c0f4c036bf59d",
            ReplyMacKey: "9e5a24d9162503925b5f033bed9d4a1fa7db000ec0a95a9ce9e28e91db98144e135a78b56e0eb40829db100e82c3bb2d"
                + "6b076685eae94f1f2bd18a005cca67df",
            Reply:
            [
                "000000200e060000000c7373682d7573657261757468965260d9ad84a7ed710f05d2e462",
                "000000100e3401ce877a6fe9a04a99b654de509a",
            ],
            ReplyOnTheWire:
            [
                "0000002093bc3ccfb03ee243fb769cae065bce53669eb8df6f46f96f384b83f72e75f3a3bc38e3ab691e83b4f3e5f942b529293b"
                    + "f434f181ac37c64a68366f37f875c9ff39118c2b50ae5e335b208d011a5f69c64fcde0349667b6b259665182ba48d8a5",
                "0000001047acd49a8e3b4f607240a65a448407e94df5ba06bed66ad61a943d2b1c2d61f0552a2ad911e1685af16f82106c14577d"
                    + "9b5ef60f9179ca82b13dec2796628afac315b785350a06cac8d0b3dc133325e1",
            ]
        ),
        new(
            "aes128-ctr sha2-256-etm",
            IsStrict: false,
            Key: "25c721fe7939b5882bad30a157b9a8d2",
            Iv: "20e510276b5433116545f79aa2ed0bd4",
            MacKey: "973cb8121b551beade455c9eac241e9f2b3e9a1957f6ab79d697d51d4577283d",
            Sent: "0000002011d78f6223b764a1ef6da86bcdc38192e4a781a3b0658df5048c95bd70db7caec85104af0ada0ac223133c46"
                + "9986e914e3c53603f2b8c02647fe737c14a160cb00000030b3f29a1359d65fff2e3599f91f24d07bfd0f4bdd9e0199c1"
                + "2379993906d32a1655fdaab42f11b45322f1a532db3551898e61b232715372f7f0bb9e51d1740fff08ea08516e4d56c5"
                + "4ec3ba80e5b1fafe",
            ReplyKey: "e4a855e54be6efaaa486096f03f2c1c1",
            ReplyIv: "34e3c04dde383f7bf6354bb55087e24d",
            ReplyMacKey: "3a0bb11cc88edf57179f45e1a9701a8c166e09eb1fe72cc50be20faa891835a9",
            Reply:
            [
                "000000200e060000000c7373682d7573657261757468810280a0922f5a79fc2611da078b",
                "000000100e3418537e8ddce81b5de1b7e47bee62",
            ],
            ReplyOnTheWire:
            [
                "000000206d0df64633524252379ea820580813ef7275437e91450dd2684ce3956192b62ca7262fa053587cf9ccbed1740818fe4b"
                    + "675e4fdb772c43f52c9559f6c0e25654",
                "000000109bb7f1befad3c9dbd77d56d69693a2e62fb21e2460ffa58c5d04e373abb755ddbad85453b38e489b383fa3281772c1dd",
            ]
        ),
    ];

    public static TheoryData<string> Names => [.. All.Select(capture => capture.Suite)];

    // Three packets came before in the clear, KEXINIT, the key exchange message and NEWKEYS; strict key exchange forgets them.
    internal uint FirstSequenceNumber => IsStrict ? 0u : 3u;

    internal int TagSize => PacketSuite.Of(Suite).TagSize;

    internal static OpenSshCapture Of(string suite) => All.Single(capture => capture.Suite == suite);

    internal PacketReference Client() =>
        new(PacketSuite.Of(Suite), Convert.FromHexString(Key), Convert.FromHexString(Iv), Convert.FromHexString(MacKey));

    internal PacketReference Server() =>
        new(
            PacketSuite.Of(Suite),
            Convert.FromHexString(ReplyKey),
            Convert.FromHexString(ReplyIv),
            Convert.FromHexString(ReplyMacKey)
        );
}
