using System.Buffers.Binary;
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

    // In Jpeg mode a data byte can span several input bytes (FF 00, fill before it). To report BytePosition exactly, the
    // input offset just past each recently loaded byte is noted when such a byte is loaded, for it and the ones before
    // it; the accumulator holds at most eight. The bytes from the _plainFrom-th on span one input byte each.
    private OffsetRing _loadedEnds;
    private long _loaded;
    private long _plainFrom;

    public int Marker { get; private set; } = -1;

    public int MarkerPosition { get; private set; } = -1;

    public long OverrunBits { get; private set; }

    public readonly int BytePosition
    {
        get
        {
            int unread = _bits >> 3;
            if (_loaded - unread >= _plainFrom || unread == 0)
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

    /// <summary>Loads what fits. False when fewer than 32 bits are left, which only the methods that count overruns may read.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFill32()
    {
        if (_bits < 32)
            Refill();
        return _bits >= 32;
    }

    /// <summary>
    /// The loaded bits, the next one highest, for a caller that keeps them in locals over many short reads. It takes at
    /// most <paramref name="count"/> of them and gives back the rest with <see cref="PutBack"/>, before any other call.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Take(out ulong bits, out int count)
    {
        bits = _accumulator;
        count = _bits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PutBack(ulong bits, int count)
    {
        _consumed += _bits - count;
        _accumulator = bits;
        _bits = count;
    }

    private void Refill()
    {
        if (_bits <= 56 && !_stopped && _data.Length - _position >= 8)
        {
            ulong eight = BinaryPrimitives.ReadUInt64BigEndian(_data[_position..]);
            if (_stuffing == ByteStuffing.None || !HasFullByte(eight))
            {
                int count = (64 - _bits) >> 3;
                _accumulator |= (eight & (ulong.MaxValue << (64 - (8 * count)))) >> _bits;
                _bits += 8 * count;
                _position += count;
                _loaded += count;
                return;
            }
        }
        RefillByByte();
    }

    private static bool HasFullByte(ulong eight) => ((~eight - 0x0101010101010101UL) & eight & 0x8080808080808080UL) != 0;

    private void RefillByByte()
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
                for (int back = 0; back < 8 && _loaded - back > _plainFrom; back++)
                    _loadedEnds[(int)((_loaded - back - 1) % LoadedOffsetCount)] = _position - back;
                _position = next + 1;
                _loadedEnds[(int)(_loaded % LoadedOffsetCount)] = _position;
                _plainFrom = _loaded + 1;
            }
            else
            {
                _position++;
            }
            _accumulator |= (ulong)value << (56 - _bits);
            _bits += 8;
            _loaded++;
        }
    }

    [InlineArray(LoadedOffsetCount)]
    private struct OffsetRing
    {
        private int _element;
    }
}
