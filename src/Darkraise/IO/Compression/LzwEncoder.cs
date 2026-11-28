using System.Buffers;
using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

// The encoder's table is one entry ahead of a decoder's, so its widths and Clears are placed where a decoder, adding
// its entry one code later, expects them.
internal sealed class LzwEncoder
{
    private const int MaxCodeSize = 12;
    private const int TableSize = 1 << MaxCodeSize;
    private const int HashBits = 13;
    private const int HashSize = 1 << HashBits;

    private readonly LzwOptions _options;
    private readonly MsbBitWriter? _msb;
    private readonly LsbBitWriter? _lsb;
    private readonly int _clear;

    // Open addressing over (prefix code << 8 | symbol) + 1, 0 marking an empty slot; at most half the slots are used.
    private readonly int[] _keys = new int[HashSize];
    private readonly short[] _codes = new short[HashSize];
    private int _width;
    private int _next;
    private int _current = -1;
    private bool _finished;

    public LzwEncoder(LzwOptions options, IBufferWriter<byte> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MinimumCodeSize, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MinimumCodeSize, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(options.EarlyChange);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.EarlyChange, 1);
        _options = options;
        if (options.BitOrder == BitOrder.Lsb)
            _lsb = new LsbBitWriter(output);
        else
            _msb = new MsbBitWriter(output);
        _clear = 1 << options.MinimumCodeSize;
        Reset();
        Emit(_clear);
    }

    public void Encode(ReadOnlySpan<byte> data)
    {
        if (_finished)
            throw new InvalidOperationException("The encoder has already finished its stream.");
        int i = 0;
        if (_current < 0)
        {
            if (data.IsEmpty)
                return;
            _current = CheckSymbol(data[0]);
            i = 1;
        }
        int earlyChange = _options.EarlyChange;
        for (; i < data.Length; i++)
        {
            int symbol = CheckSymbol(data[i]);
            int key = ((_current << 8) | symbol) + 1;
            int slot = (int)((uint)key * 2654435761u >> (32 - HashBits));
            while (_keys[slot] != 0 && _keys[slot] != key)
                slot = (slot + 1) & (HashSize - 1);
            if (_keys[slot] == key)
            {
                _current = _codes[slot];
                continue;
            }

            Emit(_current);
            if (earlyChange == 0 && _next == TableSize)
            {
                Emit(_clear);
                Reset();
            }
            else
            {
                _keys[slot] = key;
                _codes[slot] = (short)_next;
                _next++;
                // libtiff's LZWEncode: with early change the table is cleared at 4,094 entries, after adding one.
                if (earlyChange == 1 && _next == TableSize - 2)
                {
                    Emit(_clear);
                    Reset();
                }
                else if (_next - 1 + earlyChange >= 1 << _width && _width < MaxCodeSize)
                {
                    _width++;
                }
            }
            _current = symbol;
        }
    }

    public void Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The encoder has already finished its stream.");
        _finished = true;
        if (_current >= 0)
        {
            Emit(_current);
            // A decoder adds an entry for this last code before it reads the end code, and may widen for it (libtiff's
            // LZWPostEncode does the same).
            if (_next + _options.EarlyChange >= 1 << _width && _width < MaxCodeSize)
                _width++;
        }
        Emit(_clear + 1);
        if (_lsb is not null)
        {
            _lsb.PadToByte(false);
            _lsb.Flush();
        }
        else
        {
            _msb!.PadToByte(false);
            _msb.Flush();
        }
    }

    private int CheckSymbol(byte symbol)
    {
        if (symbol >= _clear)
            throw new ArgumentException(
                $"Symbol {symbol} is not below 2^{_options.MinimumCodeSize}, the minimum code size's alphabet."
            );
        return symbol;
    }

    private void Emit(int code)
    {
        if (_lsb is not null)
            _lsb.Write((uint)code, _width);
        else
            _msb!.Write((uint)code, _width);
    }

    private void Reset()
    {
        Array.Clear(_keys);
        _width = _options.MinimumCodeSize + 1;
        _next = _clear + 2;
    }
}
