using System.Buffers.Binary;
using System.Numerics;

namespace Darkraise.Audio.Flac;

/// <summary>Reads the bits of a frame, the highest of a byte first.</summary>
/// <param name="data">The frame, and what may follow it.</param>
internal ref struct FlacBits(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private ulong _cache;
    private int _left;
    private int _at;

    /// <summary>Whether more was read than there is; what was read is then 0.</summary>
    internal bool IsOver { get; private set; }

    /// <summary>The byte behind the last that was read from.</summary>
    internal readonly int BytesRead => _at - _left / 8;

    internal uint Read(int count)
    {
        if (count == 0)
            return 0;
        if (_left < count && !Fill(count))
            return 0;
        uint value = (uint)(_cache >> (64 - count));
        _cache <<= count;
        _left -= count;
        return value;
    }

    internal bool ReadFlag() => Read(1) != 0;

    /// <summary>Reads a number with a sign, of up to 33 bits.</summary>
    internal long ReadSigned(int count)
    {
        if (count == 0)
            return 0;
        ulong value = count > 32 ? (ulong)Read(1) << 32 | Read(32) : Read(count);
        return (long)(value << (64 - count)) >> (64 - count);
    }

    /// <summary>Counts the zeros before the next one, which is read too.</summary>
    internal uint ReadZeros()
    {
        uint zeros = 0;
        while (true)
        {
            if (_cache != 0)
            {
                int run = BitOperations.LeadingZeroCount(_cache);
                _cache = _cache << run << 1;
                _left -= run + 1;
                return zeros + (uint)run;
            }

            zeros += (uint)_left;
            _left = 0;
            if (!Fill(1))
                return 0;
        }
    }

    /// <summary>Reads numbers in Rice's code.</summary>
    /// <param name="values">Gets them.</param>
    /// <param name="parameter">How many low bits each has, less than 31.</param>
    internal void ReadRice(Span<int> values, int parameter)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (_left < 32)
                Fill();
            int run = BitOperations.LeadingZeroCount(_cache),
                length = run + 1 + parameter;
            uint value;
            if (length <= _left)
            {
                // The one is taken along, and falls out above the zeros.
                value = (uint)run << parameter | (uint)(_cache << run << 1 >> 1 >> (63 - parameter));
                _cache = _cache << run << 1 << parameter;
                _left -= length;
            }
            else
            {
                value = ReadZeros() << parameter | Read(parameter);
                if (IsOver)
                    return;
            }

            values[i] = (int)(value >> 1) ^ -(int)(value & 1);
        }
    }

    /// <summary>Goes on to the next whole byte.</summary>
    /// <returns>Whether the bits before it are 0.</returns>
    internal bool Align() => Read(_left & 7) == 0;

    private bool Fill(int count)
    {
        Fill();
        if (_left >= count)
            return true;
        IsOver = true;
        (_cache, _left) = (0, 0);
        return false;
    }

    private void Fill()
    {
        if (_at + 8 <= _data.Length)
        {
            _cache |= BinaryPrimitives.ReadUInt64BigEndian(_data[_at..]) >> _left;
            int bytes = (63 - _left) >> 3;
            _at += bytes;
            _left += bytes << 3;
            // What was read of the next byte is read again.
            _cache &= ulong.MaxValue << (64 - _left);
            return;
        }

        while (_left <= 56 && _at < _data.Length)
        {
            _cache |= (ulong)_data[_at++] << (56 - _left);
            _left += 8;
        }
    }
}
