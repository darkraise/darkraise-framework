using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.IO.Bits;

// Bits come out most significant first. Past the end of the data (or, in Jpeg mode, at a marker) the reader supplies
// zero bits and counts the ones consumed in OverrunBits; it never throws for exhausted input, except that ReadUe and
// ReadSe, reading 32 zero bits there, throw for a prefix over 31 zeros as for any such prefix.
internal ref struct MsbBitReader(ReadOnlySpan<byte> data, ByteStuffing stuffing = ByteStuffing.None)
{
    private const int LoadedOffsetCount = 16;

    private readonly ReadOnlySpan<byte> _data = data;
    private readonly ByteStuffing _stuffing = stuffing;

    // Left-aligned: the next bit is bit 63, and every bit below the _bits valid ones is zero.
    private ulong _accumulator;
    private int _bits;
    private int _position;
    private bool _stopped;
    private long _consumed;

    // In Jpeg mode a data byte can span several input bytes (FF 00, fill before it), so the input offset just past each
    // recently loaded byte is kept to report BytePosition exactly; the accumulator holds at most eight of them.
    private OffsetRing _loadedEnds;
    private long _loaded;

    public int Marker { get; private set; } = -1;

    public int MarkerPosition { get; private set; } = -1;

    public long OverrunBits { get; private set; }

    public readonly int BytePosition
    {
        get
        {
            int unread = _bits >> 3;
            if (_stuffing == ByteStuffing.None || unread == 0)
                return _position - unread;
            long previous = _loaded - unread - 1;
            return previous < 0 ? 0 : _loadedEnds[(int)(previous % LoadedOffsetCount)];
        }
    }

    // In Jpeg mode the input not yet loaded counts eight bits a byte: its stuffing has not been scanned.
    public readonly long BitsRemaining => _bits + (_stopped ? 0 : 8L * (_data.Length - _position));

    public uint Read(int n)
    {
        uint value = Peek(n);
        Consume(n);
        return value;
    }

    public uint Peek(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
        if (n == 0)
            return 0;
        if (_bits < n)
            Refill();
        return (uint)(_accumulator >> (64 - n));
    }

    public void Skip(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        while (n > 0)
        {
            int step = Math.Min(n, 32);
            if (_bits < step)
                Refill();
            Consume(step);
            n -= step;
        }
    }

    public void AlignToByte()
    {
        int partial = _bits & 7;
        _accumulator <<= partial;
        _bits -= partial;
        _consumed += partial;
    }

    public uint ReadUe()
    {
        int zeros = BitOperations.LeadingZeroCount(Peek(32));
        if (zeros == 32)
            throw new MalformedFileException($"Exp-Golomb code at bit {_consumed} has a prefix of more than 31 zero bits.");
        Skip(zeros);
        return Read(zeros + 1) - 1;
    }

    public int ReadSe()
    {
        uint code = ReadUe();
        int magnitude = (int)((code + 1L) / 2);
        return (code & 1) == 1 ? magnitude : -magnitude;
    }

    private void Consume(int n)
    {
        int real = Math.Min(n, _bits);
        OverrunBits += n - real;
        _accumulator <<= real;
        _bits -= real;
        _consumed += n;
    }

    private void Refill()
    {
        while (_bits <= 56 && !_stopped)
        {
            if (_position >= _data.Length)
            {
                _stopped = true;
                break;
            }
            byte value = _data[_position];
            if (value == 0xFF && _stuffing == ByteStuffing.Jpeg)
            {
                int next = _position + 1;
                while (next < _data.Length && _data[next] == 0xFF)
                    next++;
                if (next >= _data.Length)
                {
                    _stopped = true;
                    break;
                }
                if (_data[next] != 0)
                {
                    Marker = _data[next];
                    MarkerPosition = next - 1;
                    _stopped = true;
                    break;
                }
                _position = next + 1;
            }
            else
            {
                _position++;
            }
            _accumulator |= (ulong)value << (56 - _bits);
            _bits += 8;
            if (_stuffing == ByteStuffing.Jpeg)
                _loadedEnds[(int)(_loaded % LoadedOffsetCount)] = _position;
            _loaded++;
        }
    }

    [InlineArray(LoadedOffsetCount)]
    private struct OffsetRing
    {
        private int _element;
    }
}
