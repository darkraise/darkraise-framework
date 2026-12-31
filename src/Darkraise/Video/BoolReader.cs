using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Video;

/// <summary>Reads the bits of VP8 and VP9, each of which was written with how likely it is (RFC 6386, 7).</summary>
internal struct BoolReader
{
    private readonly byte[] _data;
    private readonly int _end;
    private int _at;
    private uint _range;
    private int _left;
    private ulong _value;

    /// <param name="data">What holds the bits.</param>
    /// <param name="at">Where they begin.</param>
    /// <param name="length">How many bytes they take.</param>
    internal BoolReader(byte[] data, int at, int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)at, (uint)data.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)length, (uint)(data.Length - at));
        (_data, _at, _end, _range) = (data, at, at + length, 255);
        _left = -8;
        Fill();
    }

    /// <summary>Whether more was read than there is. A writer may leave out a last byte that is 0.</summary>
    internal readonly bool IsOver => 8L * (_at - _end) > _left + 16;

    /// <summary>Whether everything that is left is 0, as it has to be behind the last bit of VP9.</summary>
    internal readonly bool HasOnlyZeros =>
        _value == 0 && (_at >= _end || !_data.AsSpan(_at, _end - _at).ContainsAnyExcept((byte)0));

    /// <summary>Reads a bit.</summary>
    /// <param name="zero">How likely it is 0, of 256.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Read(int zero)
    {
        uint split = 1 + ((_range - 1) * (uint)zero >> 8);
        if (_left < 0)
            Fill();
        ulong border = (ulong)split << 56;
        bool bit = _value >= border;
        uint range = bit ? _range - split : split;
        ulong value = bit ? _value - border : _value;
        int shift = BitOperations.LeadingZeroCount(range) - 24;
        (_range, _value) = (range << shift, value << shift);
        _left -= shift;
        return bit;
    }

    /// <summary>Reads a bit that is as likely 0 as 1.</summary>
    internal bool Read() => Read(128);

    /// <summary>Reads a number of some bits, the highest first.</summary>
    internal int ReadNumber(int bits)
    {
        int value = 0;
        while (bits-- > 0)
            value = value << 1 | (Read(128) ? 1 : 0);
        return value;
    }

    /// <summary>Reads a number and behind it whether it is below 0.</summary>
    internal int ReadSigned(int bits)
    {
        int value = ReadNumber(bits);
        return Read(128) ? -value : value;
    }

    // The value has the next bits at its top, which are 8 more than are left. Behind the end come zeros.
    private void Fill()
    {
        if (_end - _at >= 8)
        {
            int bytes = (56 - _left) / 8;
            _value |= BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(_at)) >> 64 - 8 * bytes << 56 - _left - 8 * bytes;
            _at += bytes;
            _left += 8 * bytes;
            return;
        }

        for (; _left <= 48; _left += 8)
        {
            ulong next = _at < _end ? _data[_at] : 0u;
            _value |= next << 48 - _left;
            // It may be read on for long.
            _at = Math.Min(_at + 1, int.MaxValue - 1);
        }
    }
}
