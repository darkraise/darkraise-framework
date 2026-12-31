using System.Numerics;

namespace Darkraise.Video;

/// <summary>Writes the bits of VP8 and VP9, each with how likely it is (RFC 6386, 7).</summary>
internal sealed class BoolWriter
{
    private byte[] _data = new byte[1 << 12];
    private int _length;
    private uint _low;
    private uint _range;
    private int _count;

    internal BoolWriter() => Begin();

    /// <summary>What was written, whole after <see cref="Finish"/>.</summary>
    internal ReadOnlySpan<byte> Written => _data.AsSpan(0, _length);

    internal void Begin() => (_length, _low, _range, _count) = (0, 0, 255, -24);

    /// <summary>Writes a bit.</summary>
    /// <param name="bit">The bit.</param>
    /// <param name="zero">How likely it is 0, of 256.</param>
    internal void Write(bool bit, int zero)
    {
        uint split = 1 + ((_range - 1) * (uint)zero >> 8);
        if (bit)
        {
            _low += split;
            split = _range - split;
        }

        int shift = BitOperations.LeadingZeroCount(split) - 24;
        _range = split << shift;
        _count += shift;
        if (_count >= 0)
        {
            int first = shift - _count;
            if ((_low << first - 1 & 0x8000_0000) != 0)
                Carry();
            if (_length == _data.Length)
                Array.Resize(ref _data, 2 * _length);
            _data[_length++] = (byte)(_low >> 24 - first);
            _low = _low << first & 0xFF_FFFF;
            shift = _count;
            _count -= 8;
        }

        _low <<= shift;
    }

    /// <summary>Writes a number of some bits, the highest first.</summary>
    internal void WriteNumber(int value, int bits)
    {
        while (--bits >= 0)
            Write((value >> bits & 1) != 0, 128);
    }

    /// <summary>Writes what is still held back.</summary>
    internal void Finish()
    {
        for (int i = 0; i < 32; i++)
            Write(false, 128);
        // The last byte must not look like what says that a packet holds more than one frame.
        if ((_data[_length - 1] & 0xE0) != 0xC0)
            return;
        if (_length == _data.Length)
            Array.Resize(ref _data, 2 * _length);
        _data[_length++] = 0;
    }

    private void Carry()
    {
        int at = _length - 1;
        while (_data[at] == 0xFF)
            _data[at--] = 0;
        _data[at]++;
    }
}
