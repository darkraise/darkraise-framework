using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

// Keeps its bit buffer, table and any string not yet written between calls, so input can arrive in pieces (GIF
// sub-blocks) and output can be drained in pieces.
internal sealed class LzwDecoder
{
    private const int MaxCodeSize = 12;
    private const int TableSize = 1 << MaxCodeSize;

    private readonly LzwOptions _options;
    private readonly int _clear;
    private readonly int _end;
    private readonly short[] _prefix = new short[TableSize];
    private readonly byte[] _suffix = new byte[TableSize];
    private readonly short[] _length = new short[TableSize];
    private readonly byte[] _pending = new byte[TableSize];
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
            _prefix[code] = -1;
            _suffix[code] = (byte)code;
            _length[code] = 1;
        }
        Reset();
    }

    public LzwResult Decode(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int written = 0;
        int position = 0;
        while (true)
        {
            if (_pendingStart < _pendingEnd)
            {
                int count = Math.Min(_pendingEnd - _pendingStart, output.Length - written);
                _pending.AsSpan(_pendingStart, count).CopyTo(output[written..]);
                _pendingStart += count;
                written += count;
                if (_pendingStart < _pendingEnd)
                    return new LzwResult(written, LzwStatus.OutputFull);
            }
            if (_final is { } final)
                return new LzwResult(written, final);

            while (_bits < _width)
            {
                if (position == input.Length)
                    return new LzwResult(written, LzwStatus.InputExhausted);
                if (_options.BitOrder == BitOrder.Lsb)
                    _accumulator |= (ulong)input[position++] << _bits;
                else
                    _accumulator = (_accumulator << 8) | input[position++];
                _bits += 8;
            }
            int code;
            if (_options.BitOrder == BitOrder.Lsb)
            {
                code = (int)(_accumulator & ((1UL << _width) - 1));
                _accumulator >>= _width;
                _bits -= _width;
            }
            else
            {
                _bits -= _width;
                code = (int)((_accumulator >> _bits) & ((1UL << _width) - 1));
                _accumulator &= (1UL << _bits) - 1;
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

            int first;
            if (code < _next)
            {
                Expand(code);
                first = _pending[0];
            }
            else if (code == _next && _previous >= 0)
            {
                // KwKwK: the code being defined is the previous string plus its own first byte.
                int length = Expand(_previous);
                _pending[length] = _pending[0];
                _pendingEnd = length + 1;
                first = _pending[0];
            }
            else
            {
                _final = LzwStatus.Corrupt;
                return new LzwResult(written, LzwStatus.Corrupt);
            }

            if (_previous >= 0 && _next < TableSize)
            {
                _prefix[_next] = (short)_previous;
                _suffix[_next] = (byte)first;
                _length[_next] = (short)(_length[_previous] + 1);
                _next++;
                if (_next + _options.EarlyChange >= 1 << _width && _width < MaxCodeSize)
                    _width++;
            }
            _previous = code;
        }
    }

    // Writes code's string to the start of the pending buffer and returns its length.
    private int Expand(int code)
    {
        int length = _length[code];
        for (int i = length - 1; i >= 0; i--)
        {
            _pending[i] = _suffix[code];
            code = _prefix[code];
        }
        _pendingStart = 0;
        _pendingEnd = length;
        return length;
    }

    private void Reset()
    {
        _width = _options.MinimumCodeSize + 1;
        _next = _clear + 2;
        _previous = -1;
    }
}
