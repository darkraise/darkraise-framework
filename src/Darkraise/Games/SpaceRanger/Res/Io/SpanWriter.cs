using System;
using System.Buffers.Binary;

namespace Darkraise.Games.SpaceRanger.Res.Io;

public ref struct SpanWriter
{
    private readonly Span<byte> _data;
    private int _position;

    public SpanWriter(Span<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public int Position => _position;

    public int Length => _data.Length;

    public void WriteByte(byte value)
    {
        if (_position >= _data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(_position), "Write past end of buffer.");
        }
        _data[_position++] = value;
    }

    public void WriteUInt16LE(ushort value)
    {
        EnsureRemaining(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_data.Slice(_position, 2), value);
        _position += 2;
    }

    public void WriteInt16LE(short value)
    {
        EnsureRemaining(2);
        BinaryPrimitives.WriteInt16LittleEndian(_data.Slice(_position, 2), value);
        _position += 2;
    }

    public void WriteUInt32LE(uint value)
    {
        EnsureRemaining(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_data.Slice(_position, 4), value);
        _position += 4;
    }

    public void WriteInt32LE(int value)
    {
        EnsureRemaining(4);
        BinaryPrimitives.WriteInt32LittleEndian(_data.Slice(_position, 4), value);
        _position += 4;
    }

    public void WriteBytes(ReadOnlySpan<byte> payload)
    {
        EnsureRemaining(payload.Length);
        payload.CopyTo(_data.Slice(_position, payload.Length));
        _position += payload.Length;
    }

    public void Seek(int absolutePosition)
    {
        if ((uint)absolutePosition > (uint)_data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(absolutePosition));
        }
        _position = absolutePosition;
    }

    private void EnsureRemaining(int count)
    {
        if (count < 0 || _position + count > _data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Write past end of buffer.");
        }
    }
}
