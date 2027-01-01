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

    // The bytes of input the last call to Decode took. What is left goes into the next call when the output was full.
    public int Consumed { get; private set; }

    // The bytes of output past the ones written may be zeroed.
    public LzwResult Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int written = 0;
        Consumed = 0;
        if (!Drain(output, ref written))
            return new LzwResult(written, LzwStatus.OutputFull);

        if (_final is { } final)
            return new LzwResult(written, final);

        // The state lives in locals for the loop.
        Entry[] table = _table;
        bool lsb = _options.BitOrder == BitOrder.Lsb;
        int early = _options.EarlyChange;
        int position = 0;
        ulong accumulator = _accumulator;
        int bits = _bits;
        int width = _width;
        int next = _next;
        int previous = _previous;
        LzwStatus status;
        while (true)
        {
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
                width = _options.MinimumCodeSize + 1;
                next = _clear + 2;
                previous = -1;
                continue;
            }

            if (code == _end)
            {
                status = LzwStatus.End;
                _final = status;
                break;
            }

            // A code equal to the next free one is the previous string plus its own first byte, which is the entry made
            // here, so the entry comes before the string is written.
            if (code > next || (code == next && previous < 0))
            {
                status = LzwStatus.Corrupt;
                _final = status;
                break;
            }

            if (previous >= 0 && next < TableSize)
            {
                ref readonly Entry prefix = ref table[previous];
                ulong last = table[code < next ? code : previous].First;
                int filled = prefix.Length % BlockBytes;
                table[next] =
                    filled == 0
                        ? new Entry(last, (short)previous, (short)(prefix.Length + 1), prefix.First)
                        : new Entry(prefix.Block | (last << (filled * 8)), prefix.Link, (short)(prefix.Length + 1), prefix.First);
                next++;
                if (next + early >= 1 << width && width < MaxCodeSize)
                    width++;
            }

            previous = code;
            ref readonly Entry entry = ref table[code];
            int length = entry.Length;
            if (output.Length - written >= length + BlockBytes)
            {
                if (length <= BlockBytes)
                    BinaryPrimitives.WriteUInt64LittleEndian(output[written..], entry.Block);
                else
                    Expand(entry, output[written..]);
                written += length;
                continue;
            }

            Expand(entry, _pending);
            _pendingStart = 0;
            _pendingEnd = length;
            if (!Drain(output, ref written))
            {
                status = LzwStatus.OutputFull;
                break;
            }
        }

        _accumulator = accumulator;
        _bits = bits;
        _width = width;
        _next = next;
        _previous = previous;
        Consumed = position;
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
