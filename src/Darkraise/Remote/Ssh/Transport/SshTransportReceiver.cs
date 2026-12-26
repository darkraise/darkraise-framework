using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// The receiving half of a transport: the bytes that arrived, the packets in them, and what each packet may be. The receive loop
// owns it, reads into the room it gives, and calls Open; nothing here waits, so a test or a fuzz target can call it as well.
//
// What the peer may send depends on where its side of a key exchange stands (RFC 4253 section 7.1), and everything else ends the
// connection before anyone looks at it. Until its first NEWKEYS nothing is authenticated: whoever sits on the path could have
// written it (CVE-2023-46445). In a later exchange the same holds from its KEXINIT to its NEWKEYS. With strict key exchange
// (draft-ietf-sshm-strict-kex section 3.2) not even the messages that mean nothing are allowed in the first exchange, because
// they move the sequence numbers.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportReceiver : IDisposable
{
    private enum PeerStep
    {
        // Outside an exchange: its KEXINIT may come.
        Outside,

        // Its KEXINIT has come: a message of the method.
        Method,

        // The method is done: NEWKEYS.
        NewKeys,
    }

    private static readonly byte[] ClientLine = Encoding.ASCII.GetBytes(SshIdentification.Client);

    private readonly SshTransport _transport;
    private readonly SshIdentification _identification;
    private readonly PacketOpener _opener;

    // The bytes from _start to _end are what has arrived and was not used yet. The array comes from the pool and may be longer
    // than the capacity, which is what the module asked for.
    private byte[] _buffer = RemoteBuffers.Rent(SshTransport.BufferSize);
    private int _capacity = SshTransport.BufferSize;
    private int _start;
    private int _end;

    // How many bytes the opener has asked for. It is not called again with fewer.
    private int _needed;

    private PeerStep _step;

    // The exchange under way, from the agreement until its keys are derived.
    private SshTransportExchange? _exchange;

    // The cipher of the packet behind the peer's next NEWKEYS.
    private PacketCipher? _nextKeys;

    // What the server showed for its host key in the first exchange, and was accepted: the key, or the whole certificate. Every
    // later exchange has to show the same bytes again. Key is the host's own in both cases.
    private (ReadOnlyMemory<byte> Shown, SshPublicKey Key, bool HasCertificate)? _accepted;

    // The names for old servers alone that an exchange of this connection has agreed on. Each is said once.
    private readonly HashSet<string> _oldAlgorithms = [];

    // What to go on with once Awaited has completed.
    private Action? _next;

    public SshTransportReceiver(SshTransport transport)
    {
        _transport = transport;
        _identification = new SshIdentification(
            transport.Limits,
            transport.Limits.MaxLinesBeforeIdentification,
            transport.Endpoint
        );
        _opener = new PacketOpener(transport.Limits, transport.Endpoint);
    }

    // What the connect has to do before another packet is opened, null when there is nothing. Open goes on once it is completed.
    public Task? Awaited { get; private set; }

    // The free part of the buffer, for the next read. What is left of the last one moves to the front, so no read may be pending.
    // The buffer grows only when the bytes that Open asked for do not fit: a packet's length has been judged by then.
    public Memory<byte> MakeRoom(int needed)
    {
        int held = _end - _start;
        if (needed > _capacity)
        {
            byte[] larger = RemoteBuffers.Rent(needed);
            _buffer.AsSpan(_start, held).CopyTo(larger);
            RemoteBuffers.Return(_buffer, clear: true);
            _buffer = larger;
            _capacity = needed;
        }
        else if (_start > 0)
        {
            _buffer.AsSpan(_start, held).CopyTo(_buffer);
        }

        _start = 0;
        _end = held;
        return _buffer.AsMemory(held, _capacity - held);
    }

    // So many bytes were read into the room.
    public void Advance(int count) => _end += count;

    // Opens the packets that have arrived, one after the other, until the next one is incomplete, the connect has to answer first
    // or the connection has ended. Returns how many bytes have to stand in the buffer for the next one, and 0 in the other cases.
    public int Open()
    {
        while (!_transport.HasEnded && GoOn())
        {
            Span<byte> received = _buffer.AsSpan(_start, _end - _start);
            if (_identification.Line.IsEmpty)
            {
                bool isComplete = _identification.TryRead(received, out int consumed);
                _start += consumed;
                if (!isComplete)
                {
                    // A line has no declared length, so what is asked for doubles.
                    int held = _end - _start;
                    return checked(held + Math.Max(held, 1));
                }

                OnIdentified();
                continue;
            }

            if (received.Length < _needed)
            {
                return _needed;
            }

            uint sequenceNumber = _opener.SequenceNumber;
            if (!_opener.TryOpen(received, out ReadOnlySpan<byte> payload, out int size))
            {
                _needed = size;
                return size;
            }

            _needed = 0;
            _start += size;
            TransportLog.Received(_transport.Logger, _transport.Endpoint, payload[0], size);
            Take(payload, sequenceNumber);
            _transport.ReplaceWornKeys(_opener.Packets, _opener.Bytes);
        }

        return 0;
    }

    // The failure for a stream that has ended. Before a server has said what it is, its last line says why it refuses.
    public RemoteConnectionException EndOfStream()
    {
        string message = $"The server {_transport.Endpoint} closed the connection.";
        if (_identification.Line.IsEmpty)
        {
            ReadOnlySpan<byte> rest = _buffer.AsSpan(_start, _end - _start);
            string? lastLine = rest.IsEmpty ? _identification.LastLine : RemoteText.EscapeShort(rest);
            message = string.IsNullOrEmpty(lastLine)
                ? $"The server {_transport.Endpoint} closed the connection before it identified itself."
                : $"The server {_transport.Endpoint} closed the connection before it identified itself. Its last line was"
                    + $" \"{lastLine}\".";
        }

        return new RemoteConnectionException(message, isTransient: true, _transport.Endpoint) { Phase = _transport.Phase };
    }

    // Judges one payload and acts on it. The sequence number is that of its packet.
    public void Take(ReadOnlySpan<byte> payload, uint sequenceNumber)
    {
        byte number = payload[0];
        switch (number)
        {
            case SshMessage.Disconnect:
                _transport.EndByPeer(ReadDisconnect(payload));
                return;
            case SshMessage.KexInit when _step == PeerStep.Outside:
                OnKexInit(payload, sequenceNumber);
                return;
            case >= SshMessage.KexFirst and <= SshMessage.KexLast when _step == PeerStep.Method:
                OnMethodMessage(payload);
                return;
            case SshMessage.NewKeys when _step == PeerStep.NewKeys:
                OnNewKeys(payload);
                return;
            case SshMessage.Ignore
            or SshMessage.Debug
            or SshMessage.Unimplemented when _transport.HasPeerKeys || !_transport.IsStrict:
                OnNotice(payload);
                return;
        }

        if (!_transport.HasPeerKeys || _step != PeerStep.Outside)
        {
            throw OutOfPlace(number);
        }

        switch (number)
        {
            case SshMessage.NewKeys or (>= SshMessage.KexFirst and <= SshMessage.KexLast):
                throw OutOfPlace(number);
            case SshMessage.ExtInfo:
                // A server may announce again just before the login succeeds, and not after it (RFC 8308 section 2.4).
                if (!_transport.IsAuthenticated)
                {
                    _transport.Extensions = SshServerExtensions.Read(payload, _transport.Limits, _transport.Endpoint);
                }

                return;
            case SshMessage.Ping:
                var ping = new WireReader(payload[1..], "The PING", _transport.Endpoint);
                ReadOnlySpan<byte> data = ping.ReadString();
                ping.ExpectEnd();
                _transport.OwePong(data);
                return;
            case SshMessage.Pong:
                return;
            case SshMessage.ServiceAccept or (>= SshMessage.UserAuthRequest and < 128):
                Deliver(payload, sequenceNumber);
                return;
            default:
                _transport.OweUnimplemented(sequenceNumber);
                return;
        }
    }

    public void Dispose()
    {
        _opener.Dispose();
        _exchange?.Dispose();
        _nextKeys?.Dispose();
        byte[] buffer = _buffer;
        _buffer = [];
        _start = 0;
        _end = 0;
        if (buffer.Length > 0)
        {
            RemoteBuffers.Return(buffer, clear: true);
        }
    }

    // Whether packets may be opened. What the connect was awaited for is done first, here on the loop.
    private bool GoOn()
    {
        if (Awaited is not { } answer)
        {
            return true;
        }

        if (!answer.IsCompleted)
        {
            return false;
        }

        Action? next = _next;
        Awaited = null;
        _next = null;
        next?.Invoke();
        return Awaited is null;
    }

    private void Await(Task answer, Action? next)
    {
        Awaited = answer;
        _next = next;
    }

    private void OnIdentified()
    {
        TransportLog.Identified(_transport.Logger, _transport.Endpoint, _identification.Line.Span);
        _transport.Enter(RemotePhase.KeyExchange);
        _transport.Handshake.Identified.TrySetResult();
        Await(_transport.Handshake.MayOpen.Task, null);
    }

    // In the first exchange this side's KEXINIT may still have to be made, and may depend on the server's.
    private void OnKexInit(ReadOnlySpan<byte> payload, uint sequenceNumber)
    {
        KexInit server = KexInit.Read(payload, _transport.Limits, _transport.Endpoint);
        _step = PeerStep.Method;
        if (_transport.HasPeerKeys)
        {
            Begin(_transport.AnswerExchange(), server);
            return;
        }

        _transport.HostKeyAlgorithms = server.Lists.HostKeys;
        SshTransportHandshake handshake = _transport.Handshake;
        handshake.ServerOffered.TrySetResult(server);
        Await(
            handshake.Offered.Task,
            () =>
            {
                KexInit client = handshake.Offered.Task.Result;
                RequireFirst(client, server, sequenceNumber);
                Begin(client, server);
            }
        );
    }

    // Strict or not is settled here for as long as the connection lasts: servers leave the marker out of their later KEXINITs. A
    // strict one sends its first KEXINIT before any other packet.
    private void RequireFirst(KexInit client, KexInit server, uint sequenceNumber)
    {
        _transport.IsStrict = KexNegotiation.IsStrict(client.Lists, server.Lists);
        if (_transport.IsStrict && sequenceNumber != 0)
        {
            throw new RemoteProtocolException(
                "The server has strict key exchange and sent another packet before its KEXINIT.",
                _transport.Endpoint
            );
        }
    }

    private void Begin(KexInit client, KexInit server)
    {
        TransportLog.Negotiating(_transport.Logger, _transport.Endpoint, client.Lists, server.Lists);
        _exchange = new SshTransportExchange(client, server, _transport.IsStrict, _transport.Endpoint);
        using var output = new WireBuffer(2048);
        _exchange.Start(output);
        _transport.SendInExchange(output.Span.ToArray());
    }

    private void OnMethodMessage(ReadOnlySpan<byte> payload)
    {
        SshTransportExchange exchange = _exchange!;
        using var output = new WireBuffer();
        bool isDone = exchange.Receive(payload, output);
        if (output.Length > 0)
        {
            _transport.SendInExchange(output.Span.ToArray());
        }

        if (!isDone)
        {
            return;
        }

        _step = PeerStep.NewKeys;
        (SshPublicKey key, SshCertificate? certificate) = exchange.Prove(
            ClientLine,
            _identification.Line.Span,
            _transport.Algorithms.MinimumRsaKeySize,
            _transport.Limits
        );
        ReadOnlyMemory<byte> shown = certificate?.Blob ?? key.Blob;
        if (_accepted is { } accepted)
        {
            // Nobody is asked again, so nothing is sent or opened under the new keys unless this is what was accepted. A
            // certificate that has run out in the meantime does not end the connection: it was judged when it was accepted.
            if (!shown.Span.SequenceEqual(accepted.Shown.Span))
            {
                bool isSameKey = key == accepted.Key;
                string what =
                    certificate is null ? (isSameKey ? "the same host key without its certificate" : "another host key")
                    : accepted.HasCertificate ? "another host certificate"
                    : isSameKey ? "a certificate over the host key that it had shown alone"
                    : "another host key, in a certificate";
                throw new SshHostKeyException(
                    $"The server {_transport.Endpoint} showed {what} when the keys were exchanged again:"
                        + $" {key.KeyType} {key.Fingerprint}.",
                    ContextOf(key, certificate, exchange.Agreement),
                    isSameKey ? null : HostKeyStatus.Changed
                )
                {
                    IsDuringConnection = true,
                };
            }

            string[] added = [.. exchange.Agreement.LegacyAlgorithms.Where(_oldAlgorithms.Add)];
            TransportLog.UsesMoreOldAlgorithms(_transport.Logger, _transport.Endpoint, added);
            ChangeKeys();
            return;
        }

        _transport.SessionId = exchange.Hash;
        _transport.HostKeyBlob = exchange.HostKeyBlob;
        _transport.HostKeySignature = exchange.HostKeySignature;
        _transport.Enter(RemotePhase.HostKeyVerification);
        var info = new SshTransportInfo
        {
            ServerIdentification = Encoding.UTF8.GetString(_identification.Line.Span),
            HostKey = key,
            Agreement = exchange.Agreement,
            StrictKeyExchange = _transport.IsStrict,
        };
        _transport.Handshake.KeyProven.TrySetResult((info, ContextOf(key, certificate, exchange.Agreement)));
        Await(
            _transport.Handshake.KeyAccepted.Task,
            () =>
            {
                _accepted = (shown, key, certificate is not null);
                _oldAlgorithms.UnionWith(info.Agreement.LegacyAlgorithms);
                ChangeKeys();
            }
        );
    }

    // What a verifier judges, with what this connection asks of the authority behind a certificate.
    private HostKeyContext ContextOf(SshPublicKey key, SshCertificate? certificate, KexAgreement agreement)
    {
        SshAlgorithms algorithms = _transport.Algorithms;
        return new HostKeyContext(_transport.Endpoint, key)
        {
            Certificate = certificate,
            HostKeyAlgorithm = agreement.HostKey,
            AuthoritySignatures = algorithms.AuthoritySignaturesInEffect,
            MinimumRsaKeySize = algorithms.MinimumRsaKeySize,
            AllowsBareKey = algorithms.HostKeys.Any(algorithm => SshSignatureAlgorithms.KeyTypeOf(algorithm) == key.KeyType),
        };
    }

    // The host key is accepted. The exchange has done its work then, and its secrets go.
    private void ChangeKeys()
    {
        SshTransportExchange exchange = _exchange!;
        ReadOnlySpan<byte> sessionId = _transport.SessionId.Span;
        _nextKeys = exchange.CreateCipher(toServer: false, sessionId);
        _transport.SendNewKeys(exchange.CreateCipher(toServer: true, sessionId));
        exchange.Dispose();
        _exchange = null;
    }

    private void OnNewKeys(ReadOnlySpan<byte> payload)
    {
        new WireReader(payload[1..], "NEWKEYS", _transport.Endpoint).ExpectEnd();
        _opener.ChangeKeys(_nextKeys!, _transport.IsStrict);
        _nextKeys = null;
        _step = PeerStep.Outside;
        _transport.OnPeerKeys();
    }

    // IGNORE and DEBUG are for nobody, and so is an UNIMPLEMENTED before there are keys.
    private void OnNotice(ReadOnlySpan<byte> payload)
    {
        if (payload[0] != SshMessage.Unimplemented || !_transport.HasPeerKeys)
        {
            return;
        }

        var reader = new WireReader(payload[1..], "The UNIMPLEMENTED", _transport.Endpoint);
        uint sequenceNumber = reader.ReadUInt32();
        reader.ExpectEnd();
        TransportLog.Unimplemented(_transport.Logger, _transport.Endpoint, sequenceNumber);

        // The server does not know global requests: for the one who asked that is a refusal.
        if (_transport.TryTakeRefusal(sequenceNumber, out bool isOwn) && !isOwn)
        {
            _transport.Handler?.OnPacket([SshMessage.RequestFailure]);
        }
    }

    private void Deliver(ReadOnlySpan<byte> payload, uint sequenceNumber)
    {
        byte number = payload[0];
        if (
            number is SshMessage.RequestSuccess or SshMessage.RequestFailure
            && (!_transport.TryTakeAnswer(out bool isOwn) || isOwn)
        )
        {
            return;
        }

        ISshPacketHandler handler =
            _transport.Handler
            ?? throw new RemoteProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent message {number} before it was asked for anything."
                ),
                _transport.Endpoint
            );
        if (!handler.OnPacket(payload))
        {
            _transport.OweUnimplemented(sequenceNumber);
        }
        else if (number == SshMessage.UserAuthSuccess)
        {
            _transport.OnAuthenticated();
        }
    }

    // RFC 4253 section 11.1. Only the code and the text are read: some servers leave the language tag out. The codes that are not
    // transient say that the same attempt would be refused again.
    private RemoteConnectionException ReadDisconnect(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload[1..], "The DISCONNECT", _transport.Endpoint);
        uint code = reader.ReadUInt32();
        string text = RemoteText.EscapeShort(reader.ReadString());
        return new RemoteConnectionException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server {_transport.Endpoint} ended the connection with reason {code}: \"{text}\"."
            ),
            isTransient: code is not (1 or 2 or 3 or 5 or 7 or 8 or 9 or 13 or 14 or 15),
            _transport.Endpoint
        )
        {
            Phase = _transport.Phase,
            DisconnectCode = unchecked((int)code),
            DisconnectMessage = text,
        };
    }

    private RemoteProtocolException OutOfPlace(byte number)
    {
        string place =
            !_transport.HasPeerKeys ? "before its keys were proven"
            : _step == PeerStep.Outside ? "outside a key exchange"
            : "during a key exchange";
        return new RemoteProtocolException(
            string.Create(CultureInfo.InvariantCulture, $"The server sent message {number} {place}, where it has no place."),
            _transport.Endpoint
        );
    }
}
