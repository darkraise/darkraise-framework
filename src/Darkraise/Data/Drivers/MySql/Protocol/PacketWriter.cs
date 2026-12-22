using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// Writes packets into one growable buffer, so several commands go out in one write. A packet's payload is written
// between BeginPacket and EndPacket; EndPacket fills the header and, for a payload of MaxPayload bytes or more, splits
// it into physical packets in place (a payload that is an exact multiple of MaxPayload ends with an empty packet).
// Each physical packet takes the next sequence id; BeginCommand starts a command's ids at 0.
[Experimental("DRDATA001")]
internal sealed class PacketWriter : IDisposable
{
    internal const int InitialBufferSize = 8192;
    private const int HeaderSize = 4;
    private const int MaxIntegerSize = 9;

    private byte[] _buffer = DatabaseBuffers.Rent(InitialBufferSize);
    private int _length;
    private int _packetStart = -1;

    public ReadOnlyMemory<byte> Written => _buffer.AsMemory(0, _length);

    // The sequence id of the next physical packet.
    public byte SequenceId { get; set; }

    public void BeginCommand() => SequenceId = 0;

    public void Clear()
    {
        _length = 0;
        _packetStart = -1;
    }

    // Makes room for the rest of the packet being written, the headers EndPacket may insert included, so writing a secret
    // never leaves a copy in an outgrown buffer.
    public void Reserve(long payload)
    {
        long total = _length + payload;
        Ensure(payload + MaxIntegerSize + HeaderSize * (total / PacketReader.MaxPayload));
    }

    // Clear, zeroing what was written first.
    public void Erase()
    {
        CryptographicOperations.ZeroMemory(_buffer.AsSpan(0, _length));
        Clear();
    }

    public void Dispose()
    {
        if (_buffer.Length > 0)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = [];
            _length = 0;
        }
    }

    public void BeginPacket()
    {
        if (_packetStart >= 0)
        {
            throw new UnreachableException("A packet was begun inside another.");
        }

        Ensure(HeaderSize);
        _packetStart = _length;
        _length += HeaderSize;
    }

    public void EndPacket()
    {
        if (_packetStart < 0)
        {
            throw new UnreachableException("A packet was ended that was not begun.");
        }

        int start = _packetStart;
        int payload = _length - start - HeaderSize;
        _packetStart = -1;
        int extra = payload / PacketReader.MaxPayload;
        if (extra > 0)
        {
            Ensure((long)HeaderSize * extra);

            // Moves each later chunk right by the headers before it, last chunk first, so no chunk overwrites another.
            for (int i = extra; i >= 1; i--)
            {
                int source = start + HeaderSize + i * PacketReader.MaxPayload;
                int size = Math.Min(PacketReader.MaxPayload, payload - i * PacketReader.MaxPayload);
                int destination = source + HeaderSize * i;
                _buffer.AsSpan(source, size).CopyTo(_buffer.AsSpan(destination));
            }

            _length += HeaderSize * extra;
        }

        for (int i = 0; i <= extra; i++)
        {
            int size = Math.Min(PacketReader.MaxPayload, payload - i * PacketReader.MaxPayload);
            WriteHeader(start + i * (HeaderSize + PacketReader.MaxPayload), size);
        }
    }

    public void WriteByte(byte value)
    {
        Ensure(1);
        _buffer[_length++] = value;
    }

    public void WriteUInt16(ushort value)
    {
        Ensure(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_length), value);
        _length += 2;
    }

    public void WriteUInt32(uint value)
    {
        Ensure(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_length), value);
        _length += 4;
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        Ensure(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_length));
        _length += bytes.Length;
    }

    public void WriteLengthEncodedInteger(ulong value)
    {
        Ensure(MaxIntegerSize);
        Span<byte> target = _buffer.AsSpan(_length);
        switch (value)
        {
            case < 0xFB:
                target[0] = (byte)value;
                _length += 1;
                break;
            case <= 0xFFFF:
                target[0] = 0xFC;
                BinaryPrimitives.WriteUInt16LittleEndian(target[1..], (ushort)value);
                _length += 3;
                break;
            case <= 0xFFFFFF:
                target[0] = 0xFD;
                target[1] = (byte)value;
                target[2] = (byte)(value >> 8);
                target[3] = (byte)(value >> 16);
                _length += 4;
                break;
            default:
                target[0] = 0xFE;
                BinaryPrimitives.WriteUInt64LittleEndian(target[1..], value);
                _length += 9;
                break;
        }
    }

    private void WriteHeader(int at, int size)
    {
        _buffer[at] = (byte)size;
        _buffer[at + 1] = (byte)(size >> 8);
        _buffer[at + 2] = (byte)(size >> 16);
        _buffer[at + 3] = SequenceId;
        SequenceId = unchecked((byte)(SequenceId + 1));
    }

    private void Ensure(long more)
    {
        long needed = _length + more;
        if (needed > Array.MaxLength)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A write of {needed} bytes exceeds the largest buffer of {Array.MaxLength} bytes."
                )
            );
        }

        if (needed > _buffer.Length)
        {
            byte[] grown = DatabaseBuffers.Rent((int)Math.Min(Math.Max(2L * _buffer.Length, needed), Array.MaxLength));
            _buffer.AsSpan(0, _length).CopyTo(grown);
            DatabaseBuffers.Return(_buffer);
            _buffer = grown;
        }
    }
}
