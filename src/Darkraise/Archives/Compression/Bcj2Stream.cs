using System.Buffers.Binary;

namespace Darkraise.Archives.Compression;

/// <summary>
/// Undoes BCJ2, the x86 filter that splits code into four streams: the code, the targets of calls, those of jumps, and
/// range-coded bits that say which were taken out. After <c>Bcj2.c</c> of the LZMA SDK.
/// </summary>
internal sealed class Bcj2Stream : DecodingStream
{
    private const uint Top = 1 << 24;

    private readonly ByteFeed _main;
    private readonly ByteFeed _calls;
    private readonly ByteFeed _jumps;
    private readonly ByteFeed _bits;
    private readonly ushort[] _probabilities = new ushort[256 + 2];
    private readonly byte[] _target = new byte[4];
    private int _targetLeft;
    private uint _range = uint.MaxValue;
    private uint _code;
    private byte _previous;
    private uint _position;
    private long _left;

    internal Bcj2Stream(Stream main, Stream calls, Stream jumps, Stream bits, long length)
    {
        _main = new ByteFeed(main);
        _calls = new ByteFeed(calls);
        _jumps = new ByteFeed(jumps);
        _bits = new ByteFeed(bits);
        _left = length;
        Array.Fill(_probabilities, (ushort)1024);
        for (int i = 0; i < 5; i++)
            _code = (_code << 8) | _bits.Next();
    }

    public override int Read(Span<byte> buffer)
    {
        int count = (int)Math.Min(buffer.Length, _left),
            at = 0;
        while (at < count)
        {
            if (_targetLeft > 0)
            {
                buffer[at++] = _target[4 - _targetLeft--];
                continue;
            }

            byte value = _main.Next();
            buffer[at++] = value;
            _position++;
            if ((value & 0xFE) != 0xE8 && (_previous != 0x0F || (value & 0xF0) != 0x80))
            {
                _previous = value;
                continue;
            }

            int place =
                value == 0xE8 ? _previous
                : value == 0xE9 ? 256
                : 257;
            if (!ReadBit(ref _probabilities[place]))
            {
                _previous = value;
                continue;
            }

            ByteFeed source = value == 0xE8 ? _calls : _jumps;
            uint target = 0;
            for (int i = 0; i < 4; i++)
                target = (target << 8) | source.Next();
            _position += 4;
            target -= _position;
            BinaryPrimitives.WriteUInt32LittleEndian(_target, target);
            _targetLeft = 4;
            _previous = (byte)(target >> 24);
        }

        _left -= count;
        return count;
    }

    private bool ReadBit(ref ushort probability)
    {
        if (_range < Top)
        {
            _range <<= 8;
            _code = (_code << 8) | _bits.Next();
        }

        uint bound = (_range >> 11) * probability;
        if (_code < bound)
        {
            _range = bound;
            probability += (ushort)((2048 - probability) >> 5);
            return false;
        }

        _range -= bound;
        _code -= bound;
        probability -= (ushort)(probability >> 5);
        return true;
    }
}
