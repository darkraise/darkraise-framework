using System.Buffers.Binary;

namespace Darkraise.Audio.Vorbis;

// Reads a packet's bits, least significant first. Reading past the end sets EndOfPacket and yields zeros.
internal sealed class VorbisBits
{
    private byte[] _data = [];
    private int _bytes;
    private long _bits;
    private long _position;

    public bool EndOfPacket { get; private set; }

    public long Remaining => _bits - _position;

    public void Start(byte[] data, int length)
    {
        _data = data;
        _bytes = length;
        _bits = (long)length * 8;
        _position = 0;
        EndOfPacket = false;
    }

    public uint Read(int count)
    {
        if (count == 0)
            return 0;
        if (_position + count > _bits)
        {
            EndOfPacket = true;
            _position = _bits;
            return 0;
        }

        uint value = Peek(count);
        _position += count;
        return value;
    }

    public bool ReadFlag() => Read(1) != 0;

    // The next count bits (at most 32), zeros past the end, without moving.
    public uint Peek(int count)
    {
        int index = (int)(_position >> 3);
        int shift = (int)(_position & 7);
        ulong word;
        if (index + 8 <= _bytes)
        {
            word = BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(index));
        }
        else
        {
            word = 0;
            for (int i = 0; i < 8 && index + i < _bytes; i++)
                word |= (ulong)_data[index + i] << (8 * i);
        }

        return (uint)((word >> shift) & ((1UL << count) - 1));
    }

    public void Skip(int count)
    {
        if (_position + count > _bits)
        {
            EndOfPacket = true;
            _position = _bits;
            return;
        }

        _position += count;
    }

    // The value of the 32-bit float format of the Vorbis specification (section 9.2.2).
    public float ReadFloat32()
    {
        uint x = Read(32);
        double mantissa = x & 0x1FFFFF;
        int exponent = (int)((x & 0x7FE00000) >> 21);
        if ((x & 0x80000000) != 0)
            mantissa = -mantissa;
        return (float)Math.ScaleB(mantissa, exponent - 788);
    }

    public static int ILog(long value) => value <= 0 ? 0 : 64 - System.Numerics.BitOperations.LeadingZeroCount((ulong)value);
}
