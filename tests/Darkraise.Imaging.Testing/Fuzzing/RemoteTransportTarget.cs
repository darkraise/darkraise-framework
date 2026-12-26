using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-transport-packets</c> target: two selector bytes, then what an SSH server sends (RFC 4253). A second byte
/// below 252 picks this side's one key exchange method, <c>byte % 6</c> of those of the default policy. With an even first byte
/// the rest is the server's stream from its first byte on: lines, its identification, and packets in the clear, each with its
/// length and its padding; <c>byte / 16</c> is the most bytes that one read returns, 0 for no limit. With an odd one both sides
/// have their first keys, and the rest is payloads, each behind its length in two bytes, so that no framing hides them. There bit
/// 2 says that the user is logged in, bit 4 that this side wants new keys, and bit 8 that what it owes leaves after each payload.
/// </summary>
/// <remarks>
/// <para>
/// The other second bytes are what only an old server sends. 252 and 253: the rest is packets in the clear, which the target
/// itself encrypts and authenticates with <c>hmac-sha1</c> or <c>hmac-sha2-256</c>, so that a MAC hides nothing from the input;
/// they come in reads like those above. 254 and 255: the rest is one message, the group that the server names, or its reply in a
/// finite field. None of them raises a number to a power, for one power costs more than an input may.
/// </para>
/// <para>
/// The keys and the cookie of an exchange are random, and the verdict does not depend on them: no input holds a signature over
/// them, so an exchange ends at the server's reply at the latest. These are findings too: a message that reaches the layer above
/// although it is the transport's, an answer to a request that nobody made, an EXT_INFO that counts behind the login, anything
/// but the exchange between this side's KEXINIT and its NEWKEYS, anything at all behind the server's goodbye, a packet that is
/// opened although it breaks the framing, and one that keeps it and is not.
/// </para>
/// </remarks>
public static class RemoteTransportTarget
{
    /// <summary>The largest input run: a payload takes three bytes at least, so this is many of them.</summary>
    public const int MaxInputBytes = 65_536;

    // Each of the two buffers of a transport. No packet here may be so long that one would have to grow.
    private const long MaxRequest = 135_168;

    // The least that a client has to take (RFC 4253 section 6.1).
    private const int MaxPacketLength = 35_000;

    // Of AES, whose multiple a whole packet is, its length field included.
    private const int BlockSize = 16;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-transport-packets",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteTransportTarget.cs",
                "src/Darkraise/Remote/AsyncSignal.cs",
                "src/Darkraise/Remote/RemoteConnectionException.cs",
                "src/Darkraise/Remote/RemoteDiagnostics.cs",
                "src/Darkraise/Remote/Cryptography",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Ssh/Transport",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            "remote-ssh-transport-packets.dict",
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length - 2 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() =>
        {
            byte selector = input.Span[0];
            int readSize = selector < 16 ? int.MaxValue : selector / 16;
            ReadOnlySpan<byte> rest = input.Span[2..];
            switch (input.Span[1])
            {
                case 252:
                    OpenOld(rest, readSize, SshMacAlgorithm.HmacSha1);
                    break;
                case 253:
                    OpenOld(rest, readSize, SshMacAlgorithm.HmacSha256);
                    break;
                case 254:
                    ReadGroup(rest);
                    break;
                case 255:
                    ReadReply(rest);
                    break;
                case byte method:
                    using (var scene = new Scene((SshKeyExchangeAlgorithm)(method % 6)))
                    {
                        if (selector % 2 == 0)
                        {
                            scene.Connect(rest, readSize);
                        }
                        else
                        {
                            scene.Play(rest, (selector & 2) != 0, (selector & 4) != 0, (selector & 8) != 0);
                        }
                    }

                    break;
            }
        });
    }

    // Encrypt-and-MAC, where the opener has to believe a length before it can check anything. The input is what stands behind a
    // MAC that holds.
    private static void OpenOld(ReadOnlySpan<byte> packets, int readSize, SshMacAlgorithm mac)
    {
        Span<byte> wire = Seal(packets, mac, out int tagSize);
        using var opener = new PacketOpener(RemoteLimits.Default with { MaxPacketLength = MaxPacketLength });
        opener.ChangeKeys(OldCipher(mac), restartSequence: false);
        int needed = 0;
        for (int arrived = 0; arrived < wire.Length; )
        {
            arrived += Math.Min(readSize, wire.Length - arrived);
            while (arrived >= needed && arrived > 0)
            {
                ReadOnlySpan<byte> packet = packets[..SizeOf(packets)];
                if (!TryOpen(opener, wire[..arrived], packet, out needed))
                {
                    break;
                }

                packets = packets[packet.Length..];
                wire = wire[needed..];
                arrived -= needed;
                needed = 0;
            }
        }

        // What is left is a packet that was cut, or a rest that is none.
        Promise(
            wire.IsEmpty
                || needed == PacketCipher.LengthFieldSize + (long)BinaryPrimitives.ReadUInt32BigEndian(packets) + tagSize,
            "The opener waits for other bytes than the length in front promised."
        );
    }

    private static bool TryOpen(PacketOpener opener, Span<byte> wire, ReadOnlySpan<byte> packet, out int size)
    {
        bool isRight = KeepsFraming(packet);
        ReadOnlySpan<byte> payload;
        try
        {
            if (!opener.TryOpen(wire, out payload, out size))
            {
                Promise(size > wire.Length, "The opener waits although everything is there.");
                return false;
            }
        }
        catch (RemoteProtocolException e) when (isRight)
        {
            throw new InvalidOperationException("A packet that keeps the framing was refused.", e);
        }

        Promise(isRight, "A packet that breaks the framing was opened.");
        Promise(payload.SequenceEqual(packet[PacketSealer.PayloadOffset..^packet[4]]), "A payload has changed on its way.");
        return true;
    }

    // The packets one behind another as the server sends them, each with its MAC.
    private static Span<byte> Seal(ReadOnlySpan<byte> packets, SshMacAlgorithm mac, out int tagSize)
    {
        using PacketCipher cipher = OldCipher(mac);
        tagSize = cipher.TagSize;
        byte[] wire = new byte[packets.Length + (packets.Length / BlockSize * tagSize)];
        int end = 0;
        for (uint sequenceNumber = 0; packets.Length >= BlockSize; sequenceNumber++)
        {
            int size = SizeOf(packets);
            Span<byte> packet = wire.AsSpan(end, size + tagSize);
            packets[..size].CopyTo(packet);
            cipher.Seal(sequenceNumber, packet);
            packets = packets[size..];
            end += packet.Length;
        }

        return wire.AsSpan(0, end);
    }

    // Under keys that never change, so that an input means the same each time.
    private static PacketCipher OldCipher(SshMacAlgorithm mac)
    {
        (int key, int iv, int macKey) = PacketCipher.SizesOf(SshCipherAlgorithm.Aes256Ctr, mac);
        return PacketCipher.Create(SshCipherAlgorithm.Aes256Ctr, mac, new byte[key], new byte[iv], new byte[macKey]);
    }

    // How much of the input is the packet in front: what its length says, as far as it is there, in whole blocks, and one at
    // least. A cipher takes nothing else.
    private static int SizeOf(ReadOnlySpan<byte> packets)
    {
        long promised = PacketCipher.LengthFieldSize + (long)BinaryPrimitives.ReadUInt32BigEndian(packets);
        int size = (int)Math.Min(promised, packets.Length);
        return Math.Max(size - (size % BlockSize), BlockSize);
    }

    // RFC 4253 section 6: the length is that of the packet, there are four bytes of padding at least, and a payload, which starts
    // with the number of a message.
    private static bool KeepsFraming(ReadOnlySpan<byte> packet)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(packet);
        byte padding = packet[4];
        return length == packet.Length - PacketCipher.LengthFieldSize
            && length <= MaxPacketLength
            && padding >= 4
            && padding + 2 <= length
            && packet[PacketSealer.PayloadOffset] != 0;
    }

    private static void ReadGroup(ReadOnlySpan<byte> message)
    {
        DiffieHellmanGroup group = GroupExchange.ReadGroup(message);
        var modulus = new BigInteger(group.Modulus, isUnsigned: true, isBigEndian: true);
        var generator = new BigInteger(group.Generator, isUnsigned: true, isBigEndian: true);
        Promise(modulus.GetBitLength() is >= 2_048 and <= 8_192 && !modulus.IsEven, "A modulus was taken that is none.");
        Promise(generator > 1 && generator < modulus - 1, "A generator was taken that generates nothing.");
    }

    // The number of the message and three lengths of four bytes stand around the fields.
    private static void ReadReply(ReadOnlySpan<byte> message)
    {
        DiffieHellmanReply reply = DiffieHellmanReply.Read(message);
        int length = reply.HostKey.Length + reply.PublicValue.Length + reply.Signature.Length;
        Promise(reply.PublicValue is not [0, ..], "The server's value has kept a zero in front.");
        Promise(length <= message.Length - 13, "The fields of a reply are longer than the reply.");
    }

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }

    // A transport without its loops, which are this one thread here. The scene is the layer above it, and the server that reads
    // what it sends.
    private sealed class Scene : ISshPacketHandler, IHostKeyVerifier, IDisposable
    {
        private readonly SshTransport _transport;
        private readonly KexInit _offer;
        private readonly PacketOpener _server = new(RemoteLimits.Default);

        // As the server sees it: this side's KEXINIT has come and its NEWKEYS has not.
        private bool _isExchanging;

        // The requests that the layer above will still make, and those that wait for an answer.
        private int _requestsLeft = 4;
        private int _requestsWaiting;

        public Scene(SshKeyExchangeAlgorithm method)
        {
            _transport = new SshTransport(
                Stream.Null,
                new SshTransportOptions
                {
                    Endpoint = new RemoteEndpoint("fuzz.test", 22),
                    HostKeyVerifier = this,
                    Algorithms = new SshAlgorithms
                    {
                        KeyExchanges = [method],
                        Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions: true),
                    },
                    Limits = RemoteLimits.Default with { MaxPacketLength = MaxPacketLength },
                    RekeyAfterBytes = long.MaxValue,
                    RekeyAfter = Timeout.InfiniteTimeSpan,
                    RekeyTimeout = Timeout.InfiniteTimeSpan,
                }
            );
            _offer = KexInit.Create(KexLists.Offer(_transport.Algorithms, [], ChaChaPlace.AsListed));
            _transport.StartFirstExchange(_offer);
        }

        // The first exchange. The connect answers everything beforehand: it knows no key of the host, and accepts any.
        public void Connect(ReadOnlySpan<byte> stream, int readSize)
        {
            SshTransportHandshake connect = _transport.Handshake;
            connect.MayOpen.SetResult();
            connect.KeyAccepted.SetResult();
            SshTransportReceiver receiver = _transport.Receiver;
            int needed = receiver.Open();
            while (!stream.IsEmpty && !_transport.HasEnded)
            {
                Span<byte> room = receiver.MakeRoom(needed).Span;
                int count = Math.Min(stream.Length, Math.Min(room.Length, readSize));
                stream[..count].CopyTo(room);
                stream = stream[count..];
                receiver.Advance(count);
                needed = receiver.Open();
                Send();
            }

            if (!_transport.HasEnded)
            {
                _ = receiver.EndOfStream();
            }
        }

        // An open connection. Both NEWKEYS pass here, with ciphers that change nothing.
        public void Play(ReadOnlySpan<byte> steps, bool isLoggedIn, bool wantsKeys, bool answersAtOnce)
        {
            Send();
            _transport.SendNewKeys(PacketCipher.Clear());
            Send();
            _transport.OnPeerKeys();
            _transport.Attach(this);
            if (isLoggedIn)
            {
                _transport.OnAuthenticated();
            }

            if (wantsKeys)
            {
                _transport.RequestRekey();
            }

            Send();
            uint sequenceNumber = 0;
            while (steps.Length > sizeof(ushort) && !_transport.HasEnded)
            {
                int length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(steps), steps.Length - sizeof(ushort));
                ReadOnlySpan<byte> payload = steps.Slice(sizeof(ushort), length);
                steps = steps[(sizeof(ushort) + length)..];
                if (payload is [] or [0, ..])
                {
                    // No packet has such a payload: PacketOpener refuses it.
                    continue;
                }

                bool wasLoggedIn = _transport.IsAuthenticated;
                SshServerExtensions announced = _transport.Extensions;
                _transport.Receiver.Take(payload, sequenceNumber++);
                Promise(
                    !wasLoggedIn || ReferenceEquals(announced, _transport.Extensions),
                    "An EXT_INFO counted behind the login."
                );
                if (answersAtOnce)
                {
                    Send();
                }
            }

            Send();
        }

        public bool OnPacket(ReadOnlySpan<byte> payload)
        {
            byte number = payload[0];
            Promise(
                number is SshMessage.ServiceAccept or (>= SshMessage.UserAuthRequest and < 128),
                "A message of the transport reached the layer above."
            );
            if (number is SshMessage.RequestSuccess or SshMessage.RequestFailure)
            {
                Promise(_requestsWaiting > 0, "An answer came to a request that nobody made.");
                _requestsWaiting--;
            }

            return number <= SshMessage.ChannelFailure;
        }

        // string "test", and a reply is wanted.
        public int TakePacket(Span<byte> destination)
        {
            if (_requestsLeft == 0)
            {
                return 0;
            }

            _requestsLeft--;
            _requestsWaiting++;
            ReadOnlySpan<byte> request = [SshMessage.GlobalRequest, 0, 0, 0, 4, .. "test"u8, 1];
            request.CopyTo(destination);
            return request.Length;
        }

        public void OnClosed(RemoteException? cause) { }

        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nobody asks the verifier here.");

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Nobody asks the verifier here.");

        public void Dispose()
        {
            _transport.Receiver.Dispose();
            _transport.Sender.Dispose();
            _server.Dispose();
        }

        // Sends what may leave, and reads it as the server does.
        private void Send()
        {
            bool hadEnded = _transport.HasEnded;
            int length;
            while ((length = _transport.Sender.Fill()) > 0)
            {
                Promise(!hadEnded, "This side spoke behind the server's goodbye.");
                byte[] packets = _transport.Sender.Output(length).ToArray();
                for (int start = 0; start < length; )
                {
                    Judge(OpenNext(packets.AsSpan(start), out int size)[0]);
                    start += size;
                }
            }

            Promise(hadEnded || !_transport.HasEnded, "Sending ended the connection.");
        }

        // The payload of the packet in front. What the server finds wrong with it is this side's fault, and none of the input.
        private ReadOnlySpan<byte> OpenNext(Span<byte> packets, out int size)
        {
            try
            {
                if (_server.TryOpen(packets, out ReadOnlySpan<byte> payload, out size))
                {
                    return payload;
                }
            }
            catch (RemoteProtocolException e)
            {
                throw new InvalidOperationException("This side sent a packet that breaks the protocol.", e);
            }

            throw new InvalidOperationException("This side sent a packet that is not whole.");
        }

        private void Judge(byte number)
        {
            switch (number)
            {
                case SshMessage.KexInit:
                    Promise(!_isExchanging, "This side sent a second KEXINIT in one exchange.");
                    _isExchanging = true;
                    break;
                case SshMessage.KexFirst or SshMessage.NewKeys:
                    Promise(_isExchanging, "This side sent a message of an exchange outside one.");
                    _isExchanging = number != SshMessage.NewKeys;
                    break;
                case SshMessage.Unimplemented:
                    break;
                case SshMessage.Pong or SshMessage.GlobalRequest:
                    Promise(!_isExchanging, "This side sent something else in the middle of an exchange.");
                    break;
                default:
                    Promise(false, "This side sent a message that it has no reason for.");
                    break;
            }
        }
    }
}
