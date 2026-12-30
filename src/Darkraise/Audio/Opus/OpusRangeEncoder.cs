using System.Numerics;

namespace Darkraise.Audio.Opus;

/// <summary>Writes the choices of an Opus frame from its start and single bits from its end, as libopus does.</summary>
internal sealed class OpusRangeEncoder
{
    private const uint Bottom = 1u << 23;
    private const uint Top = 1u << 31;
    private const int CodeShift = 23;

    private readonly byte[] _data;
    private int _length;
    private int _at;
    private int _endAt;
    private uint _endBits;
    private int _endCount;
    private int _bitCount;
    private uint _low;

    // The last byte is held back, and how many of 255 follow it, because a carry may still change them.
    private int _held;
    private int _heldFull;

    internal OpusRangeEncoder(int mostBytes) => _data = new byte[mostBytes];

    /// <summary>The state of the encoder, which the decoder comes to too.</summary>
    internal uint Range { get; private set; }

    internal ReadOnlySpan<byte> Data => _data.AsSpan(0, _length);

    /// <summary>How many bits are used up, rounded up.</summary>
    internal int BitsUsed => _bitCount - (32 - BitOperations.LeadingZeroCount(Range));

    /// <summary>The same in eighths of a bit.</summary>
    internal int EighthsUsed => OpusRangeDecoder.CountEighths(_bitCount, Range);

    /// <summary>Whether more was written than there is room for, which damages the frame.</summary>
    internal bool IsOverfull { get; private set; }

    internal void Begin()
    {
        (_length, _at, _endAt, _endBits, _endCount, _low, _held, _heldFull) = (_data.Length, 0, 0, 0, 0, 0, -1, 0);
        (Range, _bitCount, IsOverfull) = (Top, 33, false);
    }

    /// <summary>Goes on from where another encoder is.</summary>
    internal void CopyFrom(OpusRangeEncoder other)
    {
        other._data.CopyTo(_data, 0);
        (_length, _at, _endAt, _endBits, _endCount) = (other._length, other._at, other._endAt, other._endBits, other._endCount);
        (_low, _held, _heldFull) = (other._low, other._held, other._heldFull);
        (Range, _bitCount, IsOverfull) = (other.Range, other._bitCount, other.IsOverfull);
    }

    /// <summary>Makes the frame shorter; the bits at its end move with it.</summary>
    internal void Shorten(int length)
    {
        if (_at + _endAt > length)
            throw new InvalidOperationException("More of the frame is written than is to be left of it.");
        _data.AsSpan(_length - _endAt, _endAt).CopyTo(_data.AsSpan(length - _endAt));
        _length = length;
    }

    /// <summary>Counts bits as used that are not written.</summary>
    internal void Skip(int bits) => _bitCount += bits;

    internal void Write(uint low, uint high, uint total) => WriteSteps(Range / total, low, high, total);

    internal void WriteOf(uint low, uint high, int bits) => WriteSteps(Range >> bits, low, high, 1u << bits);

    /// <summary>Writes a bit that is 1 once in 2 to the power of so many.</summary>
    internal void WriteBit(bool isSet, int rarity)
    {
        uint edge = Range >> rarity,
            rest = Range - edge;
        if (isSet)
            _low += rest;
        Range = isSet ? edge : rest;
        Normalize();
    }

    /// <summary>Writes a choice from a table that falls to 0.</summary>
    internal void WriteChoice(int choice, ReadOnlySpan<byte> table, int bits)
    {
        uint total = 1u << bits;
        WriteOf(choice > 0 ? total - table[choice - 1] : 0, total - table[choice], bits);
    }

    /// <summary>Writes a number below another, all being as likely.</summary>
    internal void WriteNumber(uint number, uint total)
    {
        const int MostBits = 8;
        uint most = total - 1;
        int bits = 32 - BitOperations.LeadingZeroCount(most) - MostBits;
        if (bits <= 0)
        {
            Write(number, number + 1, total);
            return;
        }

        uint upper = number >> bits;
        Write(upper, upper + 1, (most >> bits) + 1);
        WriteBits(number & ((1u << bits) - 1), bits);
    }

    /// <summary>Writes bits to the end.</summary>
    internal void WriteBits(uint value, int count)
    {
        if (_endCount + count > 32)
            EmptyEnd();
        _endBits |= value << _endCount;
        _endCount += count;
        _bitCount += count;
    }

    /// <summary>Writes what is held back.</summary>
    internal void Finish()
    {
        int left = BitOperations.LeadingZeroCount(Range);
        uint mask = (Top - 1) >> left,
            end = (_low + mask) & ~mask;
        if ((end | mask) >= _low + Range)
        {
            left++;
            mask >>= 1;
            end = (_low + mask) & ~mask;
        }

        for (; left > 0; left -= 8)
        {
            Carry((int)(end >> CodeShift));
            end = (end << 8) & (Top - 1);
        }

        if (_held >= 0 || _heldFull > 0)
            Carry(0);
        EmptyEnd();
        if (IsOverfull)
            return;
        _data.AsSpan(_at, _length - _at - _endAt).Clear();
        if (_endCount == 0)
            return;
        // The last bits may share a byte with the end of the choices.
        if (_endAt >= _length)
        {
            IsOverfull = true;
            return;
        }

        if (_at + _endAt >= _length && -left < _endCount)
        {
            _endBits &= (1u << -left) - 1;
            IsOverfull = true;
        }

        _data[_length - _endAt - 1] |= (byte)_endBits;
    }

    private void WriteSteps(uint step, uint low, uint high, uint total)
    {
        if (low > 0)
        {
            _low += Range - step * (total - low);
            Range = step * (high - low);
        }
        else
        {
            Range -= step * (total - high);
        }

        Normalize();
    }

    private void Normalize()
    {
        while (Range <= Bottom)
        {
            Carry((int)(_low >> CodeShift));
            _low = (_low << 8) & (Top - 1);
            Range <<= 8;
            _bitCount += 8;
        }
    }

    private void Carry(int value)
    {
        if (value == 255)
        {
            _heldFull++;
            return;
        }

        int carry = value >> 8;
        if (_held >= 0)
            Append(_held + carry);
        for (; _heldFull > 0; _heldFull--)
            Append(255 + carry);
        _held = value & 255;
    }

    private void Append(int value)
    {
        if (_at + _endAt >= _length)
            IsOverfull = true;
        else
            _data[_at++] = (byte)value;
    }

    private void EmptyEnd()
    {
        for (; _endCount >= 8; _endCount -= 8, _endBits >>= 8)
        {
            if (_at + _endAt >= _length)
                IsOverfull = true;
            else
                _data[_length - ++_endAt] = (byte)_endBits;
        }
    }
}
