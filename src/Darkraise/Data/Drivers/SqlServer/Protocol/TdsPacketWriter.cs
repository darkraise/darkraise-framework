using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// Frames one message at a time into packets of the negotiated size, in a buffer reused across messages. Each packet is
// an 8-byte header (type, status, big-endian length that counts the header, SPID 0, packet id, window 0) and its
// payload; a packet is closed only when more payload arrives, so a payload that fills its last packet exactly gets no
// empty packet after it. The framed bytes Complete returns stay valid until the next Begin.
[Experimental("DRDATA001")]
internal sealed class TdsPacketWriter : IDisposable
{
    public const int HeaderSize = 8;

    private byte[] _buffer;
    private int _packetSize;
    private int _packetStart;
    private int _end;
    private byte _type;
    private byte _packetId;
    private bool _resetConnection;
    private bool _firstPacket;

    public TdsPacketWriter(int packetSize)
    {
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

    public void Begin(byte type, bool resetConnection = false)
    {
        ObjectDisposedException.ThrowIf(_buffer.Length == 0, this);
        _type = type;
        _resetConnection = resetConnection;
        _firstPacket = true;
        _packetId = 1;
        _packetStart = 0;
        _end = HeaderSize;
    }

    // Makes room for the begun message's whole payload, so writing a secret never leaves a copy in an outgrown buffer.
    public void Reserve(int payload) =>
        EnsureCapacity(checked(_end + payload + HeaderSize * (payload / (_packetSize - HeaderSize))));

    public void WriteByte(byte value) => Write([value]);

    public void Write(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            int room = _packetStart + _packetSize - _end;
            if (room == 0)
            {
                ClosePacket(lastStatus: 0);
                _packetStart = _end;
                EnsureCapacity(_end + HeaderSize);
                _end += HeaderSize;
                room = _packetSize - HeaderSize;
            }

            int count = Math.Min(room, bytes.Length);
            EnsureCapacity(_end + count);
            bytes[..count].CopyTo(_buffer.AsSpan(_end));
            _end += count;
            bytes = bytes[count..];
        }
    }

    public ReadOnlyMemory<byte> Complete(bool ignore = false)
    {
        ClosePacket((byte)(PacketStatus.EndOfMessage | (ignore ? PacketStatus.Ignore : 0)));
        return _buffer.AsMemory(0, _end);
    }

    // Ends the message early at the packet framed at packetOffset, which goes out next as its last packet with
    // EndOfMessage|Ignore: the server drops the whole message (MS-TDS 2.2.3.1.2). A first packet keeps its reset bit.
    public void EndIgnored(int packetOffset)
    {
        byte reset = (byte)(_buffer[packetOffset + 1] & PacketStatus.ResetConnection);
        _buffer[packetOffset + 1] = (byte)(PacketStatus.EndOfMessage | PacketStatus.Ignore | reset);
    }

    // Zeroes the framed message, which carried a credential; its bytes are no longer valid.
    public void Erase()
    {
        CryptographicOperations.ZeroMemory(_buffer.AsSpan(0, _end));
        _end = 0;
    }

    public void Dispose()
    {
        if (_buffer.Length != 0)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = [];
            _end = 0;
        }
    }

    private void ClosePacket(byte lastStatus)
    {
        byte status = lastStatus;
        if (_firstPacket && _resetConnection)
        {
            status |= PacketStatus.ResetConnection;
        }

        int length = _end - _packetStart;
        Span<byte> header = _buffer.AsSpan(_packetStart, HeaderSize);
        header[0] = _type;
        header[1] = status;
        header[2] = (byte)(length >> 8);
        header[3] = (byte)length;
        header[4] = 0;
        header[5] = 0;
        header[6] = _packetId;
        header[7] = 0;
        _packetId = unchecked((byte)(_packetId + 1));
        _firstPacket = false;
    }

    private void EnsureCapacity(int needed)
    {
        if (_buffer.Length < needed)
        {
            byte[] grown = DatabaseBuffers.Rent(Math.Max(2 * _buffer.Length, needed));
            _buffer.AsSpan(0, _end).CopyTo(grown);
            DatabaseBuffers.Return(_buffer);
            _buffer = grown;
        }
    }
}
