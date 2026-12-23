using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// What the transport itself has to send, in the order in which it goes out: the messages of a key exchange, the DISCONNECT of a
// connection that ends, the replies owed to the peer, and the keep-alive. All of it goes before what the handler has.
// SshTransport uses it under its lock, and puts nothing into it once the connection ends.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportOutbox(RemoteLimits limits, RemoteEndpoint endpoint)
{
    // What the PONGs owed may hold together. A PING may be left without an answer, so a peer that pings without end and does not
    // read gets no more of the memory than this.
    private const int MaxPongBytes = 64 * 1024;

    // An UNIMPLEMENTED, and what a PONG has in front of its data: the message number and 32 bits.
    private const int ReplyHeaderSize = 1 + sizeof(uint);

    // Never what ended the connection: that may hold what the peer, or the user, sent.
    private static ReadOnlySpan<byte> DisconnectText => "The client closed the connection."u8;

    private static ReadOnlySpan<byte> KeepAliveName => "keepalive@openssh.com"u8;

    private readonly Queue<(ReadOnlyMemory<byte> Payload, PacketCipher? Keys)> _exchange = new();
    private readonly Queue<uint> _unimplemented = new();
    private readonly Queue<byte[]> _pongs = new();
    private int _pongBytes;
    private bool _keepAliveWaits;
    private int? _disconnectCode;

    // This side is between its KEXINIT and its NEWKEYS, or has no keys yet: only the messages of the exchange, UNIMPLEMENTED and
    // DISCONNECT may leave (RFC 4253 section 7.1).
    public bool IsExchanging { get; private set; } = true;

    // Keys: with NEWKEYS the cipher of the packet behind it, which belongs to the outbox until it is taken.
    public void Enqueue(ReadOnlyMemory<byte> payload, PacketCipher? keys = null) => _exchange.Enqueue((payload, keys));

    // The packet with this number held a message that nobody here knows (RFC 4253 section 11.4). The answer must be given, so one
    // more than the limit allows ends the connection.
    public void OweUnimplemented(uint sequenceNumber)
    {
        if (_unimplemented.Count + _pongs.Count >= limits.MaxPendingReplies)
        {
            throw RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxPendingReplies), limits.MaxPendingReplies, endpoint);
        }

        _unimplemented.Enqueue(sequenceNumber);
    }

    // Owes the PONG for a PING, or drops the PING when the answer would be too long or too many are owed.
    public void OwePong(ReadOnlySpan<byte> data)
    {
        int length = ReplyHeaderSize + data.Length;
        if (
            length > SshTransport.MaxMessageLength
            || _pongBytes + length > MaxPongBytes
            || _unimplemented.Count + _pongs.Count >= limits.MaxPendingReplies
        )
        {
            return;
        }

        _pongs.Enqueue(data.ToArray());
        _pongBytes += length;
    }

    // Asks the server whether it is still there. One request that has not left yet asks for all.
    public void AskKeepAlive() => _keepAliveWaits = true;

    // The connection ends. Nothing that waits goes out any more but, where there is a code, one DISCONNECT.
    public void Close(int? disconnectCode)
    {
        foreach ((_, PacketCipher? keys) in _exchange)
        {
            keys?.Dispose();
        }

        _exchange.Clear();
        _unimplemented.Clear();
        _pongs.Clear();
        _keepAliveWaits = false;
        _disconnectCode = disconnectCode;
    }

    // Writes the next payload and returns its length, 0 when nothing may leave now.
    public int Take(Span<byte> payload, out PacketCipher? keys)
    {
        keys = null;
        if (_exchange.TryDequeue(out (ReadOnlyMemory<byte> Payload, PacketCipher? Keys) message))
        {
            keys = message.Keys;
            IsExchanging = keys is null;
            message.Payload.Span.CopyTo(payload);
            return message.Payload.Length;
        }

        if (_disconnectCode is { } code)
        {
            _disconnectCode = null;
            return WriteDisconnect(payload, code);
        }

        if (_unimplemented.TryDequeue(out uint sequenceNumber))
        {
            payload[0] = SshMessage.Unimplemented;
            BinaryPrimitives.WriteUInt32BigEndian(payload[1..], sequenceNumber);
            return ReplyHeaderSize;
        }

        if (IsExchanging)
        {
            return 0;
        }

        if (_pongs.TryDequeue(out byte[]? data))
        {
            _pongBytes -= ReplyHeaderSize + data.Length;
            payload[0] = SshMessage.Pong;
            WriteString(payload[1..], data);
            return ReplyHeaderSize + data.Length;
        }

        if (_keepAliveWaits)
        {
            _keepAliveWaits = false;
            payload[0] = SshMessage.GlobalRequest;
            int end = 1 + WriteString(payload[1..], KeepAliveName);
            payload[end] = 1;
            return end + 1;
        }

        return 0;
    }

    // uint32 reason code, string description, string language tag, which stays empty.
    private static int WriteDisconnect(Span<byte> payload, int code)
    {
        payload[0] = SshMessage.Disconnect;
        BinaryPrimitives.WriteInt32BigEndian(payload[1..], code);
        int end = 1 + sizeof(int);
        end += WriteString(payload[end..], DisconnectText);
        return end + WriteString(payload[end..], []);
    }

    private static int WriteString(Span<byte> target, ReadOnlySpan<byte> value)
    {
        BinaryPrimitives.WriteInt32BigEndian(target, value.Length);
        value.CopyTo(target[sizeof(int)..]);
        return sizeof(int) + value.Length;
    }
}
