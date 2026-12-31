using System.Buffers.Binary;
using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

// Keeps its bit buffer, table and any string not yet written between calls, so input can arrive in pieces (GIF
// sub-blocks) and output can be drained in pieces.
internal sealed class LzwDecoder
{
    private const int MaxCodeSize = 12;
    private const int TableSize = 1 << MaxCodeSize;
    private const int BlockBytes = 8;

    private readonly LzwOptions _options;
    private readonly int _clear;
    private readonly int _end;
    private readonly Entry[] _table = new Entry[TableSize];
    private readonly byte[] _pending = new byte[TableSize + BlockBytes];
    private int _pendingStart;
    private int _pendingEnd;
    private ulong _accumulator;
    private int _bits;
    private int _width;
    private int _next;
    private int _previous = -1;
    private LzwStatus? _final;

    public LzwDecoder(LzwOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MinimumCodeSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MinimumCodeSize, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(options.EarlyChange);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.EarlyChange, 1);
        _options = options;
        _clear = 1 << options.MinimumCodeSize;
        _end = _clear + 1;
        for (int code = 0; code < _clear; code++)
        {
            _table[code] = new Entry((ulong)code, 0, 1, (byte)code);
        }
        Reset();
    }

    // The bytes of output past the ones written may be zeroed.
    public LzwResult Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int written = 0;
        if (!Drain(output, ref written))
            return new LzwResult(written, LzwStatus.OutputFull);

        bool lsb = _options.BitOrder == BitOrder.Lsb;
        int position = 0;
        ulong accumulator = _accumulator;
        int bits = _bits;
        LzwStatus status;
        while (true)
        {
            if (_final is { } final)
            {
                status = final;
                break;
            }

            int width = _width;
            if (bits < width)
            {
                if (input.Length - position >= sizeof(uint))
                {
                    ReadOnlySpan<byte> four = input.Slice(position, sizeof(uint));
                    accumulator = lsb
                        ? accumulator | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(four) << bits)
                        : (accumulator << 32) | BinaryPrimitives.ReadUInt32BigEndian(four);
                    position += sizeof(uint);
                    bits += 32;
                }
                else
                {
                    while (bits < width && position < input.Length)
                    {
                        accumulator = lsb ? accumulator | ((ulong)input[position] << bits) : (accumulator << 8) | input[position];
                        position++;
                        bits += 8;
                    }

                    if (bits < width)
                    {
                        status = LzwStatus.InputExhausted;
                        break;
                    }
                }
            }

            bits -= width;
            int code;
            if (lsb)
            {
                code = (int)accumulator & ((1 << width) - 1);
                accumulator >>= width;
            }
            else
            {
                code = (int)(accumulator >> bits) & ((1 << width) - 1);
            }

            if (code == _clear)
            {
                Reset();
                continue;
            }

            if (code == _end)
            {
                _final = LzwStatus.End;
                continue;
            }

            // A code equal to the next free one is the previous string plus its own first byte, which is the entry Add
            // makes, so the entry comes before the string is written.
            int next = _next;
            int previous = _previous;
            if (code > next || (code == next && previous < 0))
            {
                _final = LzwStatus.Corrupt;
                continue;
            }

            if (previous >= 0 && next < TableSize)
            {
                Add(next, previous, _table[code < next ? code : previous].First);
            }

            _previous = code;
            Entry entry = _table[code];
            if (output.Length - written >= entry.Length + BlockBytes)
            {
                Expand(entry, output[written..]);
                written += entry.Length;
                continue;
            }

            Expand(entry, _pending);
            _pendingStart = 0;
            _pendingEnd = entry.Length;
            if (!Drain(output, ref written))
            {
                status = LzwStatus.OutputFull;
                break;
            }
        }

        _accumulator = accumulator;
        _bits = bits;
        return new LzwResult(written, status);
    }

    // Copies what fits of the string that waits, and says whether all of it did.
    private bool Drain(Span<byte> output, ref int written)
    {
        int count = Math.Min(_pendingEnd - _pendingStart, output.Length - written);
        _pending.AsSpan(_pendingStart, count).CopyTo(output[written..]);
        _pendingStart += count;
        written += count;
        return _pendingStart == _pendingEnd;
    }

    private void Add(int code, int previous, byte last)
    {
        Entry prefix = _table[previous];
        int filled = prefix.Length % BlockBytes;
        _table[code] =
            filled == 0
                ? new Entry(last, (short)previous, (short)(prefix.Length + 1), prefix.First)
                : new Entry(prefix.Block | ((ulong)last << (filled * 8)), prefix.Link, (short)(prefix.Length + 1), prefix.First);
        _next = code + 1;
        if (_next + _options.EarlyChange >= 1 << _width && _width < MaxCodeSize)
            _width++;
    }

    // Writes entry's string from its last block to its first; target holds up to seven bytes more than the string.
    private void Expand(Entry entry, Span<byte> target)
    {
        int at = (entry.Length - 1) & -BlockBytes;
        BinaryPrimitives.WriteUInt64LittleEndian(target[at..], entry.Block);
        while (at > 0)
        {
            at -= BlockBytes;
            entry = _table[entry.Link];
            BinaryPrimitives.WriteUInt64LittleEndian(target[at..], entry.Block);
        }
    }

    private void Reset()
    {
        _width = _options.MinimumCodeSize + 1;
        _next = _clear + 2;
        _previous = -1;
    }

    // A string as its last one to eight bytes, the first of them lowest and the rest of the block zero, and the entry
    // whose string is everything before that block.
    private readonly record struct Entry(ulong Block, short Link, short Length, byte First);
}
