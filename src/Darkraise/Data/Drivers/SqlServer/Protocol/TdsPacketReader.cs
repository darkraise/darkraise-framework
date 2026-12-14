using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// Reads the payload of one server message at a time as a contiguous view over the read buffer. Every packet header is
// checked (length between the header size and the negotiated packet size, the type the message started with) and cut
// out of the buffer by moving the previous packet's unread payload over it, so a token that spans packets reads in
// place and only partial tokens are ever moved. The token and the deadline are checked once per packet. Buffer growth
// is sized by the caller's EnsureAsync count, which the caller checks against its limits first.
[Experimental("DRDATA001")]
internal sealed class TdsPacketReader : IDisposable
{
    private const int HeaderSize = TdsPacketWriter.HeaderSize;

    private Stream _stream;
    private byte[] _buffer;
    private int _packetSize;

    // [_position, _payloadEnd) is unread payload of the current message; [_payloadEnd, _filled) is raw stream bytes,
    // the first _packetRemaining of which (or fewer) belong to the current packet.
    private int _position;
    private int _payloadEnd;
    private int _filled;
    private int _packetRemaining;
    private bool _lastPacket = true;
    private bool _firstPacket;
    private byte _messageType;
    private long _messagePosition;

    public TdsPacketReader(Stream stream, int packetSize)
    {
        _stream = stream;
        PacketSize = packetSize;
        _buffer = DatabaseBuffers.Rent(packetSize);
    }

    public int PacketSize
    {
        get => _packetSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, HeaderSize);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, ushort.MaxValue);
            _packetSize = value;
        }
    }

    // The status byte of the packet read last.
    public byte Status { get; private set; }

    public ReadOnlySpan<byte> Payload => _buffer.AsSpan(_position, _payloadEnd - _position);

    public ReadOnlyMemory<byte> PayloadMemory => _buffer.AsMemory(_position, _payloadEnd - _position);

    // The payload bytes of the current message consumed so far.
    public long MessagePosition => _messagePosition;

    // Bytes read from the stream and not yet consumed: unread payload, or the start of a later message.
    public bool HasBufferedBytes => _filled > _position;

    // Every packet of the message has arrived and all of its payload has been consumed.
    public bool MessageComplete => _lastPacket && _packetRemaining == 0 && _position == _payloadEnd;

    // True when consuming count more buffered bytes would complete the message.
    public bool CompletesMessage(int count) => _lastPacket && _packetRemaining == 0 && _position + count == _payloadEnd;

    public void UseStream(Stream stream) => _stream = stream;

    // The request in flight's bound on each socket read. While set, a read is never cancelled through the token, which
    // would leave TLS and the TDS stream out of step: the wait arms it instead, and it stops the request at the server.
    public IReadWait? Wait { get; set; }

    // Expects the next packet to open a message of the given type.
    public void StartMessage(byte type)
    {
        ObjectDisposedException.ThrowIf(_buffer.Length == 0, this);
        if (!MessageComplete)
        {
            throw new InvalidOperationException("The previous message has not been read to its end.");
        }

        _messageType = type;
        _messagePosition = 0;
        _firstPacket = true;
        _lastPacket = false;
    }

    public void Advance(int count)
    {
        Debug.Assert(count >= 0 && count <= _payloadEnd - _position);
        _position += count;
        _messagePosition += count;
    }

    // deadline is a Stopwatch timestamp; long.MaxValue means none.
    public ValueTask EnsureAsync(int count, long deadline, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_buffer.Length == 0, this);
        if (_payloadEnd - _position >= count)
        {
            return ValueTask.CompletedTask;
        }

        return EnsureSlowAsync(count, deadline, cancellationToken);
    }

    // Reads a whole message of the given type, at most maxBytes of payload, into one contiguous view that stays valid
    // until the next read.
    public async ValueTask<ReadOnlyMemory<byte>> ReadMessageAsync(
        byte type,
        int maxBytes,
        long deadline,
        CancellationToken cancellationToken
    )
    {
        StartMessage(type);
        while (!_lastPacket || _packetRemaining > 0)
        {
            if (_payloadEnd - _position + _packetRemaining > maxBytes)
            {
                throw new DatabaseProtocolException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The server sent a message longer than the {maxBytes} bytes expected."
                    )
                );
            }

            await StepAsync(maxBytes, deadline, cancellationToken).ConfigureAwait(false);
        }

        ReadOnlyMemory<byte> message = PayloadMemory;
        _messagePosition += message.Length;
        _position = _payloadEnd;
        return message;
    }

    public void Dispose()
    {
        if (_buffer.Length != 0)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = [];
        }
    }

    private async ValueTask EnsureSlowAsync(int count, long deadline, CancellationToken cancellationToken)
    {
        while (_payloadEnd - _position < count)
        {
            if (_lastPacket && _packetRemaining == 0)
            {
                throw new DatabaseProtocolException("The server sent a message that ends inside a token.");
            }

            await StepAsync(count, deadline, cancellationToken).ConfigureAwait(false);
        }
    }

    // One step towards `count` payload bytes: takes the current packet's bytes already read, reads more of them, or
    // reads and checks the next packet's header.
    private async ValueTask StepAsync(int count, long deadline, CancellationToken cancellationToken)
    {
        if (_packetRemaining > 0)
        {
            int raw = _filled - _payloadEnd;
            if (raw == 0)
            {
                await FillAsync(count, cancellationToken).ConfigureAwait(false);
                raw = _filled - _payloadEnd;
            }

            int take = Math.Min(raw, _packetRemaining);
            _payloadEnd += take;
            _packetRemaining -= take;
            return;
        }

        if (Wait is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline)
        {
            throw new DatabaseTimeoutException(
                "The server did not answer within the command timeout.",
                isTransient: false,
                outcomeUnknown: true
            );
        }

        while (_filled - _payloadEnd < HeaderSize)
        {
            await FillAsync(count, cancellationToken).ConfigureAwait(false);
        }

        ReadHeader();
    }

    // Checks the header at _payloadEnd and cuts it out of the buffer by moving the unread payload before it forward.
    private void ReadHeader()
    {
        ReadOnlySpan<byte> header = _buffer.AsSpan(_payloadEnd, HeaderSize);
        byte type = header[0];
        byte status = header[1];
        int length = (header[2] << 8) | header[3];
        if (length < HeaderSize || length > _packetSize)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Packet Size is {_packetSize}; the server declared a packet of {length} bytes."
                )
            );
        }

        if (type != _messageType)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent a packet of type 0x{type:X2} {(_firstPacket ? "where" : "inside")} a message of type 0x{_messageType:X2}{(_firstPacket ? " was expected" : "")}."
                )
            );
        }

        int unread = _payloadEnd - _position;
        _buffer.AsSpan(_position, unread).CopyTo(_buffer.AsSpan(_position + HeaderSize));
        _position += HeaderSize;
        _payloadEnd += HeaderSize;
        _packetRemaining = length - HeaderSize;
        _lastPacket = (status & PacketStatus.EndOfMessage) != 0;
        _firstPacket = false;
        Status = status;
    }

    // One read from the stream into the free end of the buffer. A full buffer is compacted, and grown only when it
    // still cannot hold `count` payload bytes and a packet header.
    private async ValueTask FillAsync(int count, CancellationToken cancellationToken)
    {
        if (_filled == _buffer.Length)
        {
            Compact();
            if (_filled == _buffer.Length)
            {
                Grow(count + HeaderSize + _packetSize);
            }
        }

        int read;
        IReadWait? wait = Wait;
        try
        {
            if (wait is null)
            {
                read = await _stream.ReadAsync(_buffer.AsMemory(_filled), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                wait.ArmRead(cancellationToken);
                try
                {
                    read = await _stream.ReadAsync(_buffer.AsMemory(_filled), CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    wait.Disarm();
                }
            }
        }
        catch (Exception e) when (e is IOException || (wait is not null && e is ObjectDisposedException))
        {
            throw new DatabaseConnectionException(
                "The connection to the server broke while reading.",
                isTransient: false,
                outcomeUnknown: true,
                e
            );
        }

        if (read == 0)
        {
            throw new DatabaseConnectionException("The server closed the connection.", isTransient: false, outcomeUnknown: true);
        }

        _filled += read;
    }

    private void Compact()
    {
        if (_position == 0)
        {
            return;
        }

        _buffer.AsSpan(_position, _filled - _position).CopyTo(_buffer);
        _payloadEnd -= _position;
        _filled -= _position;
        _position = 0;
    }

    private void Grow(int size)
    {
        byte[] grown = DatabaseBuffers.Rent(size);
        _buffer.AsSpan(0, _filled).CopyTo(grown);
        DatabaseBuffers.Return(_buffer);
        _buffer = grown;
    }
}

// Bounds one socket read of the request in flight with its timeout and token (SqlServer.Attention).
[Experimental("DRDATA001")]
internal interface IReadWait
{
    void ArmRead(CancellationToken cancellationToken);

    void Disarm();
}
