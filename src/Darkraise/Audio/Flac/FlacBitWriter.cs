using System.Buffers.Binary;
using System.Numerics;

namespace Darkraise.Audio.Flac;

/// <summary>Writes the bits of a frame, the greatest first.</summary>
internal sealed class FlacBitWriter
{
    private byte[] _data = new byte[1 << 14];
    private ulong _waiting;
    private int _waitingBits;
    private int _length;

    internal void Clear() => (_waiting, _waitingBits, _length) = (0, 0, 0);

    /// <summary>Writes up to 32 bits of a number, whose other bits may be anything.</summary>
    internal void Write(uint value, int bits)
    {
        if (bits == 0)
            return;
        _waiting = _waiting << bits | value & uint.MaxValue >> (32 - bits);
        _waitingBits += bits;
        if (_waitingBits < 32)
            return;
        if (_length + 4 > _data.Length)
            Array.Resize(ref _data, 2 * _data.Length);
        _waitingBits -= 32;
        BinaryPrimitives.WriteUInt32BigEndian(_data.AsSpan(_length), (uint)(_waiting >> _waitingBits));
        _length += 4;
    }

    /// <summary>Writes a number as so many zeros and a one.</summary>
    internal void WriteZeros(uint count)
    {
        for (; count >= 32; count -= 32)
            Write(0, 32);
        Write(1, (int)count + 1);
    }

    /// <summary>Writes a number in the form of a character of UTF-8, with up to 36 bits.</summary>
    internal void WriteLikeText(ulong value)
    {
        if (value < 0x80)
        {
            Write((uint)value, 8);
            return;
        }

        // Each further byte has six bits, and the first one less with each of them.
        int bits = 64 - BitOperations.LeadingZeroCount(value),
            more = 1;
        while (bits > 6 * more + 6 - more)
            more++;
        uint mark = 0xFFu << (7 - more) & 0xFF;
        Write(mark | (uint)(value >> 6 * more), 8);
        while (--more >= 0)
            Write(0x80 | (uint)(value >> 6 * more) & 0x3F, 8);
    }

    /// <summary>Fills up the last byte with zeros and gives all of them.</summary>
    internal ReadOnlySpan<byte> Finish()
    {
        Write(0, -_waitingBits & 7);
        if (_length + 4 > _data.Length)
            Array.Resize(ref _data, 2 * _data.Length);
        while (_waitingBits > 0)
        {
            _waitingBits -= 8;
            _data[_length++] = (byte)(_waiting >> _waitingBits);
        }

        return _data.AsSpan(0, _length);
    }
}
