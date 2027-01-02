using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Darkraise.IO.Bits;

// Bits come out least significant first. Past the end of the data the reader supplies zero bits and counts the ones
// consumed in OverrunBits; it never throws for exhausted input.
internal ref struct LsbBitReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    // Right-aligned: the next bit is bit 0, and every bit above the _bits valid ones is zero.
    private ulong _accumulator;
    private int _bits;
    private int _position;

    public long OverrunBits { get; private set; }

    public readonly int BytePosition => _position - (_bits >> 3);

    public readonly long BitsRemaining => _bits + 8L * (_data.Length - _position);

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
        return (uint)(_accumulator & ((1UL << n) - 1));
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
        _accumulator >>= partial;
        _bits -= partial;
    }

    // The next n bits, at most 32, when the caller knows n to be valid.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint PeekUnchecked(int n)
    {
        if (_bits < n)
            Refill();
        return (uint)_accumulator;
    }

    // Takes n bits, at most 32, that a peek has loaded.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Consume(int n)
    {
        int real = n;
        if (n > _bits)
        {
            real = _bits;
            OverrunBits += n - real;
        }
        _accumulator >>= real;
        _bits -= real;
    }

    // The reader's state for a loop that reads many bits: its fields stay in registers where the reader's do not. What is
    // read from it is given back with Leave.
    internal readonly Window Enter() => new(_accumulator, _bits, _position);

    internal void Leave(in Window window)
    {
        _accumulator = window.Bits & ((1UL << window.Count) - 1);
        _bits = window.Count;
        _position = window.Position;
    }

    internal struct Window(ulong bits, int count, int position)
    {
        // The next bit is bit 0. Above the Count valid ones lie zeros or the bits that follow them in the data.
        internal ulong Bits = bits;
        internal int Count = count;
        internal int Position = position;

        // Makes 56 bits valid or more; eight bytes must lie at Position in data, which is that of the reader entered.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Refill(ref byte data)
        {
            ulong next = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref data, Position));
            Bits |= (BitConverter.IsLittleEndian ? next : BinaryPrimitives.ReverseEndianness(next)) << Count;
            int bytes = (63 - Count) >> 3;
            Position += bytes;
            Count += 8 * bytes;
        }

        // The next n bits, at most 31, that are valid.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Take(int n)
        {
            int value = (int)((uint)Bits & ((1u << n) - 1));
            Bits >>= n;
            Count -= n;
            return value;
        }
    }

    private void Refill()
    {
        if (_data.Length - _position >= 8)
        {
            int count = (63 - _bits) >> 3;
            _accumulator |= BinaryPrimitives.ReadUInt64LittleEndian(_data[_position..]) << _bits;
            _position += count;
            _bits += 8 * count;
            _accumulator &= (1UL << _bits) - 1;
            return;
        }
        while (_bits <= 56 && _position < _data.Length)
        {
            _accumulator |= (ulong)_data[_position++] << _bits;
            _bits += 8;
        }
    }
}
