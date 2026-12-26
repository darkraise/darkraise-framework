using System.Buffers.Binary;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// Servers that do not keep to the protocol. Each one ends the connection with an exception of the module, at once and without a
// larger buffer, and nothing that it sent out of place reaches anybody.
public sealed class SshTransportHostileTests
{
    // What a server sends in the first exchange instead of a payload of its own. A row is made when its test runs, for this table
    // is looked into whenever the tests are listed.
    private static readonly Dictionary<string, Func<Row>> FirstExchange = new()
    {
        // Nothing is authenticated yet, so whoever sits on the path could have sent these (CVE-2023-46445).
        ["an EXT_INFO"] = static () => InFrontOfReply("message 7 ", TransportMessage.ExtInfo("ssh-ed25519")),
        ["a SERVICE_ACCEPT"] = static () =>
            InFrontOfReply("message 6 ", TransportMessage.Text(SshMessage.ServiceAccept, "ssh-userauth")),
        ["a USERAUTH_SUCCESS"] = static () => InFrontOfReply("message 52 ", [SshMessage.UserAuthSuccess]),
        ["a channel message"] = static () => InFrontOfReply("message 94 ", [SshMessage.ChannelData, 0, 0, 0, 0, 0, 0, 0, 0]),
        ["a PING"] = static () => InFrontOfReply("message 192 ", TransportMessage.Data(SshMessage.Ping, 4)),
        ["an unknown message"] = static () => InFrontOfReply("message 200 ", [200]),
        ["a NEWKEYS before the reply"] = static () => InFrontOfReply("message 21 ", [SshMessage.NewKeys]),
        ["a packet without a payload"] = static () => InFrontOfReply("it leaves no payload", []),
        ["a second KEXINIT"] = static () => new("message 20 ", static offer => [offer, offer]) { Number = SshMessage.KexInit },
        ["a KEXINIT that is cut short"] = static () =>
            new("KEXINIT is malformed", static offer => [offer[..^1]]) { Number = SshMessage.KexInit },
        ["an endless list"] = static () =>
            new("MaxNameListLength is 32768", static offer => [WithEndlessList(offer)])
            {
                Number = SshMessage.KexInit,
                Limit = nameof(RemoteLimits.MaxNameListLength),
            },

        // The method and the host key.
        ["nothing in common"] = static () =>
            new("No key exchange method could be agreed on", static reply => [reply], 3)
            {
                KeyExchanges = ["diffie-hellman-group14-sha256"],
                Kind = SshAlgorithmKind.KeyExchange,
            },
        ["a point off its curve"] = static () =>
            new("no point of nistp256", static reply => [Replace(reply, value: LastBitFlipped)], 3)
            {
                KeyExchanges = ["ecdh-sha2-nistp256"],
            },
        ["a point of small order"] = static () => InReply("a point of small order", value: static _ => new byte[32]),
        ["a value of another length"] = static () => InReply("has 31 bytes", value: static value => value[1..]),
        ["bytes that are no host key"] = static () =>
            InReply("The server's host key was refused.", hostKey: static _ => [1, 2, 3]),
        ["a host key of another type"] = static () =>
            InReply("but ssh-ed25519 was agreed on", hostKey: static _ => PeerKeys.EcdsaP256Host.PublicKey.Blob.ToArray()),
        ["another host key than it signs with"] = static () =>
            InReply("signature over the key exchange", hostKey: static _ => PeerKeys.OtherEd25519Host.PublicKey.Blob.ToArray()),
        ["a wrong signature"] = static () => InReply("signature over the key exchange", signature: LastBitFlipped),
        ["a signature named ssh-rsa"] = static () =>
            InReply("signature over the key exchange", signature: static signature => WithName("ssh-rsa", signature)) with
            {
                HostKeys = static () => [PeerKeys.RsaHost],
            },
        ["an RSA key of 1,024 bits"] = static () =>
            InReply("has 1024 bits; at least 2048") with
            {
                Kind = SshAlgorithmKind.HostKey,
                HostKeys = static () => [PeerKeys.Rsa1024Host],
            },
        ["an RSA key of 1,024 bits that signs with SHA-256"] = static () =>
            InReply("has 1024 bits; at least 2048") with
            {
                Kind = SshAlgorithmKind.HostKey,
                HostKeys = static () => [PeerKeys.Rsa1024Host],
                HostKeyAlgorithms = ["rsa-sha2-256"],
            },

        // Another blob is another fingerprint, so a key that was revoked would come back as an unknown one.
        ["an RSA key with a needless zero byte"] = static () =>
            InReply("The server's host key was refused.", hostKey: WithZeroInFrontOfExponent) with
            {
                HostKeys = static () => [PeerKeys.RsaHost],
            },
        ["an ECDSA key off its curve"] = static () =>
            InReply("signature over the key exchange", hostKey: LastBitFlipped) with
            {
                HostKeys = static () => [PeerKeys.EcdsaP256Host],
            },
    };

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, bool> FirstExchangeRows()
    {
        var rows = new TheoryData<string, bool>();
        foreach (string name in FirstExchange.Keys)
        {
            rows.Add(name, true);
            rows.Add(name, false);
        }

        return rows;
    }

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(FirstExchangeRows))]
    public async Task In_the_first_exchange_every_other_message_ends_the_connect(string sends, bool isStrict)
    {
        Row row = FirstExchange[sends]();
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = MarkersFor(isStrict),
            HostKeys = row.HostKeys(),
            KeyExchanges = row.KeyExchanges,
            HostKeyAlgorithms = row.HostKeyAlgorithms,
            Outgoing = payload =>
                payload.Span[0] == row.Number
                    ? [.. row.Instead(payload.ToArray()).Select(static part => (ReadOnlyMemory<byte>)part)]
                    : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };

        RemoteProtocolException breach = await Assert.ThrowsAnyAsync<RemoteProtocolException>(() => run.ConnectAsync());

        // Algorithms that do not fit have an exception of their own, which nothing else that a server does wrong gets.
        Assert.Equal(row.Kind, (breach as SshAlgorithmException)?.Kind);
        Assert.Contains(row.Says, breach.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, breach.Endpoint);
        Assert.Equal(row.Limit, breach.Limit);
        Assert.Equal((uint)row.Code, run.GoodbyeInTheClear());
        Assert.Empty(verifier.Asked);
        Assert.Equal(1, run.Wire.ReadBuffers);
        Assert.Equal(1, run.Wire.Disposals);
    }

    // The connect has asked the verifier by then, which a server cannot keep it from. What it sends twice does not count twice.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_reply_ends_the_connect(bool isStrict)
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = MarkersFor(isStrict),
            Outgoing = static payload => payload.Span[0] == SshMessage.KexReply ? [payload, payload] : [payload],
        };
        await using var run = new TransportRun(_clock, server);

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());

        Assert.Contains("message 31 before its keys were proven", breach.Message, StringComparison.Ordinal);
    }

    // Without strict key exchange these messages mean nothing and are allowed at any time (RFC 4253 section 11). With it each of
    // them would move the sequence numbers, which is what the Terrapin attack needs (CVE-2023-48795).
    [Theory(Timeout = 30_000)]
    [InlineData(SshMessage.Ignore, SshMessage.KexInit, "sent another packet before its KEXINIT")]
    [InlineData(SshMessage.Ignore, SshMessage.KexReply, "message 2 before its keys were proven")]
    [InlineData(SshMessage.Ignore, SshMessage.NewKeys, "message 2 before its keys were proven")]
    [InlineData(SshMessage.Debug, SshMessage.KexInit, "sent another packet before its KEXINIT")]
    [InlineData(SshMessage.Debug, SshMessage.KexReply, "message 4 before its keys were proven")]
    [InlineData(SshMessage.Unimplemented, SshMessage.KexInit, "sent another packet before its KEXINIT")]
    [InlineData(SshMessage.Unimplemented, SshMessage.KexReply, "message 3 before its keys were proven")]
    public async Task Messages_that_mean_nothing_are_dropped_but_not_with_strict_key_exchange(byte number, byte next, string says)
    {
        byte[] notice = [number, 0, 0, 0, 0];
        await using (TransportRun strict = Run(isStrict: true))
        {
            RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => strict.ConnectAsync());
            Assert.Contains(says, breach.Message, StringComparison.Ordinal);
        }

        // The sequence numbers count them all the same, which AES-CTR with an HMAC shows.
        await using TransportRun lenient = Run(isStrict: false);
        await lenient.LogInAsync();
        await lenient.EndAsync();

        TransportRun Run(bool isStrict) =>
            new(
                _clock,
                new SshServerPeerOptions
                {
                    Time = _clock,
                    Markers = MarkersFor(isStrict),
                    Ciphers = ["aes256-ctr"],
                    Outgoing = payload => payload.Span[0] == next ? [notice, payload] : [payload],
                }
            );
    }

    // ChaCha20 is safe with strict key exchange alone, whatever the two sides offer.
    [Fact(Timeout = 30_000)]
    public async Task ChaCha20_is_refused_without_strict_key_exchange()
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = [],
            Ciphers = ["chacha20-poly1305@openssh.com"],
        };
        await using var run = new TransportRun(_clock, server);

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

        Assert.Contains("ChaCha20-Poly1305", refused.Message, StringComparison.Ordinal);
        Assert.Equal(SshAlgorithmKind.Cipher, refused.Kind);
        Assert.Equal(TransportRun.Endpoint, refused.Endpoint);
        Assert.Equal(3u, run.GoodbyeInTheClear());
    }

    // A server may guess the method and send its first message along (RFC 4253 section 7.1). A wrong guess is dropped, and counts
    // in the sequence numbers. A right one is the answer, which no server can give before it was asked.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Of_a_guess_one_message_is_dropped_if_it_was_wrong(bool isStrict)
    {
        await using (TransportRun wrong = Run("ecdh-sha2-nistp256"))
        {
            await wrong.LogInAsync();
            await wrong.Peer.RekeyAsync().WaitAsync(Token);
            await wrong.RoundTripAsync();
            await wrong.EndAsync();
        }

        await using TransportRun right = Run("curve25519-sha256");
        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => right.ConnectAsync());
        Assert.Equal(3, breach.CodeToSend);

        TransportRun Run(string first) =>
            new(
                _clock,
                new SshServerPeerOptions
                {
                    Time = _clock,
                    Markers = MarkersFor(isStrict),
                    KeyExchanges = [first, "curve25519-sha256"],
                    Ciphers = ["aes256-ctr"],
                    Guesses = true,
                }
            );
    }

    // What a server sends before its first packet, or as its first one, whether it arrives at once or byte by byte.
    [Theory(Timeout = 30_000)]
    [InlineData("lines without end", nameof(RemoteLimits.MaxLinesBeforeIdentification))]
    [InlineData("a line without end", nameof(RemoteLimits.MaxLineLengthBeforeIdentification))]
    [InlineData("a long identification", nameof(RemoteLimits.MaxIdentificationLength))]
    [InlineData("an old protocol", null)]
    [InlineData("a packet over the limit", nameof(RemoteLimits.MaxPacketLength))]
    [InlineData("a packet of no block size", null)]
    public async Task An_identification_or_a_length_past_its_limit_ends_the_connect(string sends, string? limit)
    {
        byte[] bytes = sends switch
        {
            "lines without end" => [.. Enumerable.Repeat((byte)'\n', 1_025)],
            "a line without end" => [.. Enumerable.Repeat((byte)'a', 8_193)],
            "a long identification" => [.. "SSH-2.0-"u8, .. Enumerable.Repeat((byte)'a', 247), (byte)'\n'],
            "an old protocol" => "SSH-1.5-Peer\n"u8.ToArray(),
            "a packet over the limit" => [.. "SSH-2.0-Peer\n"u8, 0, 4, 0, 1],
            _ => [.. "SSH-2.0-Peer\n"u8, 0, 0, 0, 13],
        };
        foreach (bool readsSingleBytes in new[] { false, true })
        {
            var wire = new MemoryDuplex();
            var watched = new WatchedStream(wire.First) { ReadsSingleBytes = readsSingleBytes };
            await wire.Second.WriteAsync(bytes, Token);
            await using var run = new TransportRun(_clock);

            RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync(watched));

            Assert.Equal(limit, breach.Limit);
            Assert.Equal(TransportRun.Endpoint, breach.Endpoint);
            Assert.Equal(1, watched.ReadBuffers);
            Assert.Equal(1, watched.Disposals);
        }
    }

    // The buffer grows for a packet that is declared longer than it, once its length was judged, and for nothing else.
    [Theory(Timeout = 30_000)]
    [InlineData(120_000, 1)]
    [InlineData(200_000, 2)]
    public async Task The_buffer_grows_for_a_packet_that_needs_more(int length, int buffers)
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();

        await run.Peer.SendAsync(TransportMessage.Data(SshMessage.Ignore, length));
        await run.RoundTripAsync();

        Assert.Equal(buffers, run.Wire.ReadBuffers);
        await run.EndAsync();
    }

    // In a later exchange the messages of the layer above have ended with the server's KEXINIT (RFC 4253 section 7.1). Nothing is
    // parsed of them, and nobody sees them.
    [Theory(Timeout = 30_000)]
    [InlineData(SshMessage.ChannelData, true)]
    [InlineData(SshMessage.ChannelData, false)]
    [InlineData(SshMessage.GlobalRequest, true)]
    [InlineData(SshMessage.ServiceAccept, true)]
    [InlineData(SshMessage.ExtInfo, true)]
    [InlineData(SshMessage.Ping, true)]
    [InlineData(SshMessage.KexInit, true)]
    [InlineData(SshMessage.NewKeys, true)]
    [InlineData((byte)200, true)]
    public async Task Behind_its_later_KEXINIT_a_server_sends_the_exchange_alone(byte number, bool isStrict)
    {
        bool hasLoggedIn = false;
        byte[] message = [number, 0, 0, 0, 0, 0, 0, 0, 0];
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Markers = MarkersFor(isStrict),
            Outgoing = payload =>
                payload.Span[0] == SshMessage.KexInit && Volatile.Read(ref hasLoggedIn) ? [payload, message] : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        Task rekey = run.Peer.RekeyAsync();

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains($"message {number} during a key exchange", breach.Message, StringComparison.Ordinal);
        Assert.Same(breach, await handler.Closed);
        await Assert.ThrowsAsync<ChannelClosedException>(() => handler.ReceiveAsync(number));
        Assert.Same(SshServerExtensions.None, run.Transport.Extensions);
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    // A goodbye has its place there too: whoever sends one is not going to send its NEWKEYS any more.
    [Fact(Timeout = 30_000)]
    public async Task A_server_may_say_goodbye_behind_its_later_KEXINIT()
    {
        bool hasLoggedIn = false;
        byte[] goodbye = TransportMessage.Of(
            SshMessage.Disconnect,
            static message =>
            {
                message.WriteUInt32(11);
                message.WriteText("Restarting.");
                message.WriteText("");
            }
        );
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload =>
                payload.Span[0] == SshMessage.KexInit && Volatile.Read(ref hasLoggedIn) ? [payload, goodbye] : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        TransportHandler handler = await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        Task rekey = run.Peer.RekeyAsync();

        RemoteConnectionException end = await Assert.ThrowsAsync<RemoteConnectionException>(() => run.Transport.Closed);
        Assert.Equal(11, end.DisconnectCode);
        Assert.Equal("Restarting.", end.DisconnectMessage);
        Assert.True(end.IsTransient);
        Assert.Same(end, await handler.Closed);
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    // The verifier is not asked again, so another key, however well it signs, is refused before this side changes to the new
    // keys.
    [Theory(Timeout = 30_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_host_key_at_a_later_exchange_ends_the_connection(bool isStrict)
    {
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions { Time = _clock, Markers = MarkersFor(isStrict) };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };
        await run.LogInAsync();
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        run.Peer.HostKeys = [PeerKeys.OtherEd25519Host];

        Task rekey = run.Peer.RekeyAsync();

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.Transport.Closed);
        Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey, refused.Context.Key);
        Assert.Equal(TransportRun.Endpoint, refused.Context.Endpoint);
        Assert.Equal(HostKeyStatus.Changed, refused.Status);
        Assert.Single(verifier.Asked);
        await Assert.ThrowsAsync<EndOfStreamException>(() => run.Peer.ReceivedAsync(SshMessage.NewKeys, Token));
        await Assert.ThrowsAnyAsync<IOException>(() => rekey);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_wrong_signature_at_a_later_exchange_ends_the_connection()
    {
        bool hasLoggedIn = false;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            Outgoing = payload =>
                payload.Span[0] == SshMessage.KexReply && Volatile.Read(ref hasLoggedIn)
                    ? [Replace(payload.ToArray(), signature: LastBitFlipped)]
                    : [payload],
        };
        await using var run = new TransportRun(_clock, server);
        await run.LogInAsync();
        Volatile.Write(ref hasLoggedIn, true);

        run.Transport.RequestRekey();

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains("signature over the key exchange", breach.Message, StringComparison.Ordinal);
    }

    private static string[] MarkersFor(bool isStrict) =>
        isStrict ? [KexLists.ExtInfoServer, KexLists.StrictServer, KexLists.OpenSshStrictServer] : [KexLists.ExtInfoServer];

    private static Row InFrontOfReply(string says, byte[] payload) => new(says, reply => [payload, reply]);

    private static Row InReply(
        string says,
        Func<byte[], byte[]>? hostKey = null,
        Func<byte[], byte[]>? value = null,
        Func<byte[], byte[]>? signature = null
    ) => new(says, reply => [Replace(reply, hostKey, value, signature)], 3);

    // The reply with other parts: string K_S, string Q_S, string signature.
    private static byte[] Replace(
        byte[] reply,
        Func<byte[], byte[]>? hostKey = null,
        Func<byte[], byte[]>? value = null,
        Func<byte[], byte[]>? signature = null
    )
    {
        var reader = new WireReader(reply, "The reply");
        byte number = reader.ReadByte();
        byte[][] parts = [reader.ReadString().ToArray(), reader.ReadString().ToArray(), reader.ReadString().ToArray()];
        return TransportMessage.Of(
            number,
            message =>
            {
                message.WriteString(hostKey is null ? parts[0] : hostKey(parts[0]));
                message.WriteString(value is null ? parts[1] : value(parts[1]));
                message.WriteString(signature is null ? parts[2] : signature(parts[2]));
            }
        );
    }

    private static byte[] LastBitFlipped(byte[] bytes) => [.. bytes[..^1], (byte)(bytes[^1] ^ 1)];

    // string name, string signature.
    private static byte[] WithName(string name, byte[] signature)
    {
        var reader = new WireReader(signature, "The signature");
        _ = reader.ReadString();
        byte[] value = reader.ReadString().ToArray();
        using var renamed = new WireBuffer();
        renamed.WriteText(name);
        renamed.WriteString(value);
        return renamed.Span.ToArray();
    }

    // string "ssh-rsa", mpint e, mpint n.
    private static byte[] WithZeroInFrontOfExponent(byte[] blob)
    {
        var reader = new WireReader(blob, "The key");
        byte[] type = reader.ReadString().ToArray();
        byte[] exponent = reader.ReadString().ToArray();
        byte[] modulus = reader.ReadString().ToArray();
        using var changed = new WireBuffer();
        changed.WriteString(type);
        changed.WriteString([0, .. exponent]);
        changed.WriteString(modulus);
        return changed.Span.ToArray();
    }

    // Behind the number and the cookie comes the first list, here with 40,000 bytes.
    private static byte[] WithEndlessList(byte[] offer)
    {
        const int FirstList = 17;
        int length = BinaryPrimitives.ReadInt32BigEndian(offer.AsSpan(FirstList));
        return
        [
            .. offer[..FirstList],
            0,
            0,
            0x9C,
            0x40,
            .. Enumerable.Repeat((byte)'a', 40_000),
            .. offer[(FirstList + sizeof(int) + length)..],
        ];
    }

    // Says: what the message of the exception holds. Instead: what the server sends in place of its payload with this number.
    private sealed record Row(string Says, Func<byte[], byte[][]> Instead, int Code = 2)
    {
        public byte Number { get; init; } = SshMessage.KexReply;

        public string? Limit { get; init; }

        // The algorithms that do not fit, null where something else is wrong.
        public SshAlgorithmKind? Kind { get; init; }

        public string[]? KeyExchanges { get; init; }

        public string[]? HostKeyAlgorithms { get; init; }

        public Func<IReadOnlyList<SshPrivateKey>> HostKeys { get; init; } = static () => [PeerKeys.Ed25519Host];
    }
}
