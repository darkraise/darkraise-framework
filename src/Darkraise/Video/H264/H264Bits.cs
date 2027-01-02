using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Reads the bits of a unit (ITU-T H.264, 7.2 and 9.1), without the bytes that keep start codes out of it.</summary>
internal sealed class H264Bits
{
    // What is read behind the end is 0, and never lies behind the array.
    private const int Behind = 16;

    private byte[] _data = new byte[4096];

    // Where the last bit that is set stands, which ends the unit.
    private int _end;
    private int _position;

    /// <summary>Whether there is more than what ends the unit.</summary>
    internal bool HasMore => _position < _end;

    /// <summary>How many bits are left before what ends the unit.</summary>
    internal int Left => _end - _position;

    /// <summary>The next bit.</summary>
    internal int Position => _position;

    internal ReadOnlySpan<byte> Data => _data;

    /// <summary>How many bytes the unit has.</summary>
    internal int Length { get; private set; }

    /// <summary>Begins to read a unit.</summary>
    internal void Load(ReadOnlySpan<byte> unit)
    {
        ReadOnlySpan<byte> escape = [0, 0, 3];
        if (_data.Length < unit.Length + Behind)
            _data = new byte[Math.Max(unit.Length + Behind, _data.Length * 2)];
        int count = 0;
        while (true)
        {
            int next = unit.IndexOf(escape);
            int taken = next < 0 ? unit.Length : next + 2;
            unit[..taken].CopyTo(_data.AsSpan(count));
            count += taken;
            if (next < 0)
                break;
            unit = unit[(next + 3)..];
        }

        while (count > 0 && _data[count - 1] == 0)
            count--;
        _data.AsSpan(count, Behind).Clear();
        Length = count;
        _position = 0;
        _end = count == 0 ? 0 : count * 8 - 1 - BitOperations.TrailingZeroCount(_data[count - 1]);
    }

    /// <summary>The next 32 bits, the first on top.</summary>
    internal uint Peek()
    {
        int at = _position >> 3;
        if (at > Length)
            throw new MalformedFileException("A part of a picture of H.264 ends early.");
        return (uint)(BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(at)) << (_position & 7) >> 32);
    }

    internal void Skip(int count) => _position += count;

    internal uint Read(int count)
    {
        if (count == 0)
            return 0;
        uint value = Peek() >> 32 - count;
        _position += count;
        return value;
    }

    internal bool ReadFlag() => Read(1) != 0;

    /// <summary>Reads a number whose code tells how long it is.</summary>
    internal uint ReadUnsigned()
    {
        int zeros = BitOperations.LeadingZeroCount(Peek());
        if (zeros > 31)
            throw new MalformedFileException("A number of H.264 is too long.");
        _position += zeros;
        // With 31 zeros the code has 32 bits, of which the first is 1.
        return Read(zeros + 1) - 1;
    }

    /// <summary>Reads such a number that is at most so large.</summary>
    internal int ReadUnsigned(int most)
    {
        uint value = ReadUnsigned();
        return value <= (uint)most ? (int)value : throw new MalformedFileException("A number of H.264 is too large.");
    }

    internal int ReadSigned()
    {
        uint code = ReadUnsigned();
        return (code & 1) == 0 ? -(int)(code >> 1) : (int)(code / 2 + 1);
    }

    internal int ReadSigned(int least, int most)
    {
        int value = ReadSigned();
        return value >= least && value <= most
            ? value
            : throw new MalformedFileException("A number of H.264 is out of its range.");
    }

    internal void AlignToByte() => _position = (_position + 7) & ~7;

    /// <summary>Goes to a byte.</summary>
    internal void MoveTo(int position) => _position = position * 8;
}
