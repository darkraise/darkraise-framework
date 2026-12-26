using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The key exchanges of a scripted server, the first and the later ones alike (RFC 4253 sections 7 to 9). Either side may
// begin one, or both at once, and it is over when both NEWKEYS have passed.
// The receiving loop alone calls OnPacket and what is said to be its own. The lock guards what others see, and is never held
// while something is sent.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerExchange(SshServerPeerOptions options, SshServerPeerSender sender)
{
    // SSH_MSG_KEX_DH_GEX_INIT, _REPLY and _REQUEST (RFC 4419 section 5). The group itself goes out as 31.
    private const byte GroupInit = 32;
    private const byte GroupReply = 33;
    private const byte GroupAsk = 34;

    private readonly Lock _gate = new();
    private readonly byte[] _serverLine = Encoding.UTF8.GetBytes(options.Identification);

    // Our KEXINIT, from the moment it is put in the queue to the end of the exchange.
    private KexInit? _own;
    private bool _ownKeysPassed;
    private bool _clientKeysPassed;
    private TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _hasSession;
    private bool _hasEnded;
    private (uint Least, uint Wanted, uint Most)? _groupRequest;

    // The receiving loop's: the client's KEXINIT, from its arrival to its NEWKEYS; what the two agree on, until the client's
    // value came; in a group exchange what the hash takes of the group, from its naming to that value; the cipher of what follows
    // the client's NEWKEYS.
    private KexInit? _client;
    private KexAgreement? _agreement;
    private byte[]? _groupFields;
    private PacketCipher? _next;
    private bool _dropsGuess;

    private volatile IReadOnlyList<SshPrivateKey> _hostKeys = options.HostKeys;
    private volatile IReadOnlyList<SshCertificate> _hostCertificates = options.HostCertificates;

    // What an exchange proves the host with. The next exchange uses the keys that are set by then.
    public IReadOnlyList<SshPrivateKey> HostKeys
    {
        get => _hostKeys;
        set => _hostKeys = value;
    }

    // Those over a key of HostKeys count, from the next exchange on.
    public IReadOnlyList<SshCertificate> HostCertificates
    {
        get => _hostCertificates;
        set => _hostCertificates = value;
    }

    // The client's identification, which the receiving loop sets.
    public ReadOnlyMemory<byte> ClientLine { get; set; }

    // The first exchange hash, for good, and whether both sides have strict key exchange. The first exchange settles both.
    public ReadOnlyMemory<byte> SessionId { get; private set; }

    public bool IsStrict { get; private set; }

    // What the first exchange has shown as the host key: the whole certificate where it was one.
    public ReadOnlyMemory<byte> HostKeyBlob { get; private set; }

    // The sizes in the client's last message 34.
    public (uint Least, uint Wanted, uint Most)? GroupRequest
    {
        get
        {
            lock (_gate)
            {
                return _groupRequest;
            }
        }
    }

    // From the client's KEXINIT to its NEWKEYS, in which it may send nothing but the exchange, and before the first of them.
    public bool IsClientInExchange => _client is not null || SessionId.IsEmpty;

    // Before the first NEWKEYS of the client.
    public bool IsFirst { get; private set; } = true;

    // The server's part of the first exchange, once it knows who the client is.
    public void BeginFirst()
    {
        lock (_gate)
        {
            Begin(isFirst: true);
        }

        sender.Flush();
    }

    // Begins an exchange unless one is under way.
    public void BeginIfIdle()
    {
        lock (_gate)
        {
            if (!_hasSession || _own is not null || _hasEnded)
            {
                return;
            }

            Begin(isFirst: false);
        }

        sender.Flush();
    }

    // One whole exchange that begins after this call: behind one that is under way, the first included.
    public async Task RekeyAsync()
    {
        while (true)
        {
            Task over;
            bool isOurs;
            lock (_gate)
            {
                isOurs = _hasSession && _own is null && !_hasEnded;
                if (isOurs)
                {
                    Begin(isFirst: false);
                }

                over = _over.Task;
            }

            sender.Flush();
            await over.ConfigureAwait(false);
            if (isOurs)
            {
                return;
            }
        }
    }

    // The sender's word that our NEWKEYS leaves.
    public void OnNewKeysSealed() => Pass(isOwn: true);

    // KEXINIT, NEWKEYS or a message of the method, with the number that its packet had.
    public void OnPacket(ReadOnlySpan<byte> payload, uint sequenceNumber, PacketOpener opener)
    {
        switch (payload[0])
        {
            case SshMessage.KexInit:
                OnKexInit(payload, sequenceNumber);
                break;
            case SshMessage.NewKeys:
                Require(_next is not null && payload.Length == 1, "a NEWKEYS out of its order or with a body");
                opener.ChangeKeys(_next, IsStrict);
                _next = null;
                _client = null;
                IsFirst = false;
                Pass(isOwn: false);
                break;
            default:
                Require(_agreement is not null, "a key exchange message out of its order");
                if (_dropsGuess)
                {
                    _dropsGuess = false;
                }
                else
                {
                    OnMethodMessage(payload, _agreement);
                }

                break;
        }
    }

    // The connection has ended, and so has every exchange somebody waits for.
    public void End()
    {
        TaskCompletionSource over;
        lock (_gate)
        {
            _hasEnded = true;
            over = _over;
        }

        _next?.Dispose();
        if (over.TrySetException(new IOException("The connection ended before the key exchange did.")))
        {
            // Nobody may be waiting for it.
            _ = over.Task.Exception;
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool isRight, string fault)
    {
        if (!isRight)
        {
            throw new RemoteProtocolException($"The client broke the protocol: it sent {fault}.") { CodeToSend = 3 };
        }
    }

    // Under the lock.
    private void Begin(bool isFirst)
    {
        _own = KexInit.Create(Offer(isFirst ? options.Markers : options.LaterMarkers), options.Guesses);
        sender.EnqueueKexInit(_own.Payload.Span);
        if (options.Guesses)
        {
            sender.EnqueueInExchange(Guess());
        }
    }

    private KexLists Offer(IReadOnlyList<string> markers)
    {
        IReadOnlyList<string> ciphers =
            options.Ciphers ?? [.. SshAlgorithms.Modern.Ciphers.Select(static cipher => SshAlgorithms.NameOf(cipher))];
        IReadOnlyList<string> macs =
            options.Macs ?? [.. SshAlgorithms.Modern.Macs.Select(static mac => SshAlgorithms.NameOf(mac))];
        IReadOnlyList<string> exchanges =
            options.KeyExchanges
            ?? [.. SshAlgorithms.Modern.KeyExchanges.Select(static exchange => SshAlgorithms.NameOf(exchange))];
        return new KexLists
        {
            KeyExchanges = [.. exchanges, .. markers],
            HostKeys = options.HostKeyAlgorithms ?? HostKeyNames(),
            CiphersToServer = ciphers,
            CiphersToClient = options.CiphersToClient ?? ciphers,
            MacsToServer = macs,
            MacsToClient = options.MacsToClient ?? macs,
        };
    }

    private string[] HostKeyNames() =>
        [
            .. AlgorithmsOf(Certified().Select(static pair => pair.Key))
                .Select(static algorithm => SshSignatureAlgorithms.CertificateNameOf(algorithm)),
            .. AlgorithmsOf(HostKeys).Select(static algorithm => SshAlgorithms.NameOf(algorithm)),
        ];

    // What the keys can make, but for what no modern server offers.
    private static IEnumerable<SshSignatureAlgorithm> AlgorithmsOf(IEnumerable<SshPrivateKey> keys) =>
        keys.SelectMany(static key => key.PublicKey.SignatureAlgorithms)
            .Where(static algorithm => !SshAlgorithms.IsLegacy(algorithm))
            .Distinct();

    // The certificates, each with the key that proves it.
    private IEnumerable<(SshCertificate Certificate, SshPrivateKey Key)> Certified() =>
        from certificate in HostCertificates
        join key in HostKeys on certificate.Key equals key.PublicKey
        select (certificate, key);

    // Looks like the answer to a value that the client has not sent, which is all that a server can guess.
    private byte[] Guess()
    {
        using var reply = new WireBuffer();
        reply.WriteByte(SshMessage.KexReply);
        reply.WriteString(HostKeys[0].PublicKey.Blob.Span);
        reply.WriteString(new byte[32]);
        reply.WriteString(new byte[64]);
        return reply.Span.ToArray();
    }

    private void OnKexInit(ReadOnlySpan<byte> payload, uint sequenceNumber)
    {
        Require(_client is null, "a second KEXINIT in one key exchange");
        KexInit client = KexInit.Read(payload, options.Limits);
        _client = client;

        // The client may be the one that begins.
        BeginIfIdle();
        KexInit own;
        lock (_gate)
        {
            own = _own!;
        }

        if (IsFirst)
        {
            IsStrict = KexNegotiation.IsStrict(client.Lists, own.Lists);
            Require(!IsStrict || sequenceNumber == 0, "something in front of its KEXINIT under strict key exchange");
        }

        _agreement = KexNegotiation.Negotiate(client.Lists, own.Lists);
        _dropsGuess = client.FirstPacketFollows && _agreement.GuessIsWrong;
    }

    // The client's value, in 30, or in 32 once the server has named the group that 34 asked for.
    private void OnMethodMessage(ReadOnlySpan<byte> payload, KexAgreement agreement)
    {
        var reader = new WireReader(payload, "The client's key exchange message");
        byte number = reader.ReadByte();
        bool isGroupExchange = agreement.KeyExchange == SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256;
        byte awaited =
            !isGroupExchange ? SshMessage.KexFirst
            : _groupFields is null ? GroupAsk
            : GroupInit;
        Require(number == awaited, "a key exchange message out of its order, or one that its method does not have");
        if (number == GroupAsk)
        {
            NameGroup(ref reader);
        }
        else
        {
            Answer(ref reader, agreement);
        }
    }

    // Names the group of the options, whatever was asked for: a server may have one alone. The three sizes and the group stand in
    // the hash in front of the values.
    private void NameGroup(ref WireReader reader)
    {
        uint least = reader.ReadUInt32();
        uint wanted = reader.ReadUInt32();
        uint most = reader.ReadUInt32();
        reader.ExpectEnd();
        lock (_gate)
        {
            _groupRequest = (least, wanted, most);
        }

        Require(least <= wanted && wanted <= most, "a request for a group whose sizes contradict each other");
        DiffieHellmanGroup group = options.ExchangeGroup;
        using var fields = new WireBuffer();
        fields.WriteUInt32(least);
        fields.WriteUInt32(wanted);
        fields.WriteUInt32(most);
        fields.WriteUnsignedMpint(group.Modulus);
        fields.WriteUnsignedMpint(group.Generator);
        _groupFields = fields.Span.ToArray();

        using var message = new WireBuffer();
        message.WriteByte(SshMessage.KexReply);
        message.WriteUnsignedMpint(group.Modulus);
        message.WriteUnsignedMpint(group.Generator);
        sender.EnqueueInExchange(message.Span);
        sender.Flush();
    }

    // Q_C or e came: answers with the reply of the method and NEWKEYS, and knows from here on what the client's NEWKEYS will
    // change to.
    private void Answer(ref WireReader reader, KexAgreement agreement)
    {
        DiffieHellmanGroup? group = PeerKeyAgreement.GroupOf(agreement.KeyExchange, options.ExchangeGroup);
        ReadOnlySpan<byte> clientValue = group is null ? reader.ReadString() : reader.ReadUnsignedMpint();
        reader.ExpectEnd();

        KexInit client = _client!;
        KexInit own;
        lock (_gate)
        {
            own = _own!;
        }

        (HashAlgorithmName hash, byte[] serverValue, byte[] secret) = PeerKeyAgreement.Answer(
            agreement.KeyExchange,
            group,
            clientValue
        );
        (ReadOnlyMemory<byte> blob, SshPrivateKey key, SshSignatureAlgorithm algorithm) = HostKeyFor(agreement);
        ReadOnlySpan<byte> hostKey = blob.Span;
        using var hashFields = new WireBuffer();
        hashFields.WriteBytes(_groupFields ?? []);
        WriteValue(hashFields, clientValue, isNumber: group is not null);
        WriteValue(hashFields, serverValue, isNumber: group is not null);
        byte[] exchangeHash = ExchangeHash.Compute(
            hash,
            ClientLine.Span,
            _serverLine,
            client.Payload.Span,
            own.Payload.Span,
            hostKey,
            hashFields.Span,
            secret
        );
        if (IsFirst)
        {
            SessionId = exchangeHash;
            HostKeyBlob = blob;
        }

        ReadOnlySpan<byte> sessionId = SessionId.Span;
        _agreement = null;
        _next = KeyDerivation.CreateCipher(agreement, toServer: true, hash, secret, exchangeHash, sessionId);
        PacketCipher toClient = KeyDerivation.CreateCipher(agreement, toServer: false, hash, secret, exchangeHash, sessionId);

        using var reply = new WireBuffer();
        reply.WriteByte(_groupFields is null ? SshMessage.KexReply : GroupReply);
        reply.WriteString(hostKey);
        WriteValue(reply, serverValue, isNumber: group is not null);
        reply.WriteString(key.Sign(algorithm, exchangeHash));
        sender.EnqueueInExchange(reply.Span);
        sender.EnqueueInExchange([SshMessage.NewKeys], toClient, IsStrict);
        _groupFields = null;

        // RFC 8308 section 2.4: right behind the first NEWKEYS, to a client that said it takes one.
        if (IsFirst && client.Lists.KeyExchanges.Contains(KexLists.ExtInfoClient))
        {
            Announce();
        }

        sender.Flush();
    }

    // A curve's value and ML-KEM's are strings, and one of a finite field is a number (RFC 5656 section 4, RFC 4253 section 8).
    private static void WriteValue(WireBuffer buffer, ReadOnlySpan<byte> value, bool isNumber)
    {
        if (isNumber)
        {
            buffer.WriteUnsignedMpint(value);
        }
        else
        {
            buffer.WriteString(value);
        }
    }

    // EXT_INFO, if there is something to say.
    private void Announce()
    {
        uint count =
            (options.SignatureAlgorithms is null ? 0u : 1u)
            + (options.AnnouncesAgentForward ? 1u : 0u)
            + (options.AnnouncesHostBound ? 1u : 0u);
        if (count == 0)
        {
            return;
        }

        using var extensions = new WireBuffer();
        extensions.WriteByte(SshMessage.ExtInfo);
        extensions.WriteUInt32(count);
        if (options.SignatureAlgorithms is { } names)
        {
            extensions.WriteText("server-sig-algs");
            extensions.WriteNameList(names);
        }

        if (options.AnnouncesAgentForward)
        {
            extensions.WriteText("agent-forward");
            extensions.WriteText("0");
        }

        if (options.AnnouncesHostBound)
        {
            extensions.WriteText("publickey-hostbound@openssh.com");
            extensions.WriteText("0");
        }

        sender.EnqueueInExchange(extensions.Span);
    }

    // What is shown as the host key, and the key that signs as agreed: with a certificate over it, where one was agreed on and is
    // there. A test that offers an algorithm which none of its keys can make gets its first key all the same.
    private (ReadOnlyMemory<byte> Blob, SshPrivateKey Key, SshSignatureAlgorithm Algorithm) HostKeyFor(KexAgreement agreement)
    {
        SshSignatureAlgorithm agreed = agreement.HostKey;
        if (agreement.IsHostCertificate)
        {
            foreach ((SshCertificate certificate, SshPrivateKey certified) in Certified())
            {
                if (certified.PublicKey.SignatureAlgorithms.Contains(agreed))
                {
                    return (certificate.Blob, certified, agreed);
                }
            }
        }

        IReadOnlyList<SshPrivateKey> keys = HostKeys;
        SshPrivateKey? able = keys.FirstOrDefault(key => key.PublicKey.SignatureAlgorithms.Contains(agreed));
        SshPrivateKey shown = able ?? keys[0];
        return (shown.PublicKey.Blob, shown, able is null ? shown.PublicKey.SignatureAlgorithms[0] : agreed);
    }

    private void Pass(bool isOwn)
    {
        TaskCompletionSource? over = null;
        lock (_gate)
        {
            if (_hasEnded)
            {
                return;
            }

            _hasSession = true;
            _ownKeysPassed |= isOwn;
            _clientKeysPassed |= !isOwn;
            if (_ownKeysPassed && _clientKeysPassed)
            {
                _own = null;
                _ownKeysPassed = false;
                _clientKeysPassed = false;
                over = _over;
                _over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        over?.TrySetResult();
    }
}
