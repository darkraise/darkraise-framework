using System;
using System.Buffers.Binary;

namespace Darkraise.Games.SpaceRanger.Res.Io;

public ref struct SpanReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public SpanReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public int Position => _position;

    public int Length => _data.Length;

    public int Remaining => _data.Length - _position;

    public byte ReadByte()
    {
        if (_position >= _data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(_position), "Read past end of buffer.");
        }
        return _data[_position++];
    }

    public ushort ReadUInt16LE()
    {
        EnsureRemaining(2);
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(_data.Slice(_position, 2));
        _position += 2;
        return value;
    }

    public short ReadInt16LE()
    {
        EnsureRemaining(2);
        short value = BinaryPrimitives.ReadInt16LittleEndian(_data.Slice(_position, 2));
        _position += 2;
        return value;
    }

    public uint ReadUInt32LE()
    {
        EnsureRemaining(4);
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return value;
    }

    public int ReadInt32LE()
    {
        EnsureRemaining(4);
        int value = BinaryPrimitives.ReadInt32LittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return value;
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        EnsureRemaining(count);
        var slice = _data.Slice(_position, count);
        _position += count;
        return slice;
    }

    public void Skip(int count)
    {
        EnsureRemaining(count);
        _position += count;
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
            throw new ArgumentOutOfRangeException(nameof(count), "Read past end of buffer.");
        }
    }
}
