using System.Buffers.Binary;

namespace Darkraise.Audio.Vorbis;

/// <summary>Writes the bits of a packet, the least first, as <see cref="VorbisBits"/> reads them.</summary>
internal sealed class VorbisBitWriter
{
    private byte[] _data = new byte[4096];
    private ulong _waiting;
    private int _waitingBits;
    private int _length;

    internal void Clear() => (_waiting, _waitingBits, _length) = (0, 0, 0);

    /// <summary>Writes up to 32 bits of a number, whose other bits are 0.</summary>
    internal void Write(uint value, int bits)
    {
        _waiting |= (ulong)value << _waitingBits;
        _waitingBits += bits;
        if (_waitingBits < 32)
            return;
        Reserve();
        BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(_length), (uint)_waiting);
        _length += 4;
        _waiting >>= 32;
        _waitingBits -= 32;
    }

    internal void WriteFlag(bool flag) => Write(flag ? 1u : 0, 1);

    internal void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
            Write(value, 8);
    }

    /// <summary>Writes a whole number as the format stores fractions: 21 bits times a power of two, which is 1.</summary>
    internal void WriteFloat(int value) => Write((value < 0 ? 0x8000_0000 : 0) | 788u << 21 | (uint)Math.Abs(value), 32);

    internal byte[] ToArray()
    {
        Reserve();
        int length = _length;
        for (int bits = 0; bits < _waitingBits; bits += 8)
            _data[length++] = (byte)(_waiting >> bits);
        return _data.AsSpan(0, length).ToArray();
    }

    private void Reserve()
    {
        if (_length + 8 > _data.Length)
            Array.Resize(ref _data, 2 * _data.Length);
    }
}
