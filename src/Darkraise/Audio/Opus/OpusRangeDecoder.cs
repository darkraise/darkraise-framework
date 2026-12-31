using System.Numerics;

namespace Darkraise.Audio.Opus;

/// <summary>Reads the choices of an Opus frame from its start and single bits from its end, as libopus does.</summary>
internal sealed class OpusRangeDecoder
{
    private const uint Bottom = 1u << 23;
    private const uint Top = 1u << 31;

    private byte[] _data = [];
    private int _start;
    private int _length;
    private int _at;
    private int _endAt;
    private uint _endBits;
    private int _endCount;
    private int _bitCount;
    private uint _value;
    private uint _step;
    private int _last;

    /// <summary>The state of the decoder, which the encoder tells for checks.</summary>
    internal uint Range { get; private set; }

    /// <summary>How many bytes there are; those behind it are taken for something else.</summary>
    internal int Length => _length;

    /// <summary>How many bits are used up, rounded up.</summary>
    internal int BitsUsed => _bitCount - (32 - BitOperations.LeadingZeroCount(Range));

    /// <summary>The same in eighths of a bit.</summary>
    internal int EighthsUsed => CountEighths(_bitCount, Range);

    /// <summary>Tells eighths of a bit from whole ones and the state of a coder.</summary>
    internal static int CountEighths(int bitCount, uint range)
    {
        ReadOnlySpan<ushort> edges = [35_733, 38_967, 42_495, 46_340, 50_535, 55_109, 60_097, 65_535];
        int log = 32 - BitOperations.LeadingZeroCount(range);
        uint top = range >> (log - 16);
        int part = (int)(top >> 12) - 8;
        part += top > edges[part] ? 1 : 0;
        return (bitCount << 3) - ((log << 3) + part);
    }

    internal void Begin(byte[] data, int start, int length)
    {
        (_data, _start, _length) = (data, start, length);
        (_at, _endAt, _endBits, _endCount, _step) = (0, 0, 0, 0, 0);
        _bitCount = 9;
        Range = 1u << 7;
        _last = NextByte();
        _value = Range - 1 - (uint)(_last >> 1);
        Normalize();
    }

    /// <summary>Leaves bytes at the end to something else.</summary>
    internal void Shorten(int bytes) => _length -= bytes;

    /// <summary>Counts bits as used that are not read.</summary>
    internal void Skip(int bits) => _bitCount += bits;

    /// <summary>Where the next choice of so many falls; <see cref="Take"/> has to follow.</summary>
    internal uint Peek(uint total)
    {
        _step = Range / total;
        return total - Math.Min(_value / _step + 1, total);
    }

    internal uint PeekBits(int bits)
    {
        _step = Range >> bits;
        return (1u << bits) - Math.Min(_value / _step + 1, 1u << bits);
    }

    internal void Take(uint low, uint high, uint total)
    {
        uint left = _step * (total - high);
        _value -= left;
        Range = low > 0 ? _step * (high - low) : Range - left;
        Normalize();
    }

    /// <summary>Reads a bit that is 1 once in 2 to the power of so many.</summary>
    internal bool ReadBit(int rarity)
    {
        uint edge = Range >> rarity;
        bool isSet = _value < edge;
        if (!isSet)
            _value -= edge;
        Range = isSet ? edge : Range - edge;
        Normalize();
        return isSet;
    }

    /// <summary>Reads a choice from a table that falls to 0.</summary>
    internal int ReadChoice(ReadOnlySpan<byte> table, int bits = 8)
    {
        uint next = Range,
            step = Range >> bits,
            before;
        int choice = -1;
        do
        {
            before = next;
            next = step * table[++choice];
        } while (_value < next);

        _value -= next;
        Range = before - next;
        Normalize();
        return choice;
    }

    /// <summary>Reads a number below another, all being as likely.</summary>
    internal uint ReadNumber(uint total)
    {
        const int MostBits = 8;
        uint most = total - 1;
        int bits = 32 - BitOperations.LeadingZeroCount(most);
        if (bits <= MostBits)
        {
            uint number = Peek(total);
            Take(number, number + 1, total);
            return number;
        }

        bits -= MostBits;
        uint steps = (most >> bits) + 1,
            upper = Peek(steps);
        Take(upper, upper + 1, steps);
        return Math.Min(upper << bits | ReadBits(bits), most);
    }

    /// <summary>Reads bits from the end.</summary>
    internal uint ReadBits(int count)
    {
        if (_endCount < count)
        {
            do
            {
                _endBits |= (uint)(_endAt < _length ? _data[_start + _length - ++_endAt] : 0) << _endCount;
                _endCount += 8;
            } while (_endCount <= 24);
        }

        uint bits = _endBits & ((1u << count) - 1);
        _endBits >>= count;
        _endCount -= count;
        _bitCount += count;
        return bits;
    }

    private int NextByte() => _at < _length ? _data[_start + _at++] : 0;

    private void Normalize()
    {
        while (Range <= Bottom)
        {
            _bitCount += 8;
            Range <<= 8;
            int before = _last;
            _last = NextByte();
            _value = ((_value << 8) + (uint)(255 & ~((before << 8 | _last) >> 1))) & (Top - 1);
        }
    }
}
