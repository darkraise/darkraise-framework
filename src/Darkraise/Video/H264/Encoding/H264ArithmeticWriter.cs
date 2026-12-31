using System.Numerics;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Codes values by arithmetic (ITU-T H.264, 9.3.4).</summary>
internal sealed class H264ArithmeticWriter
{
    // The lower end of the range has ten bits, below which nothing is decided.
    private const int Window = 10;

    private readonly byte[] _contexts = new byte[H264Arithmetic.CountOfContexts];
    private byte[] _data = new byte[4096];
    private int _length;

    // The lower end of the range: how many bits it has above the window. The very first bit is always 0 and is not written.
    private ulong _low;
    private int _bits;
    private uint _range;

    /// <summary>How many symbols were written.</summary>
    internal long Symbols { get; private set; }

    /// <summary>What was written.</summary>
    internal ReadOnlySpan<byte> Data => _data.AsSpan(0, _length);

    /// <summary>Begins a slice.</summary>
    internal void Begin(int table, int quantizer)
    {
        H264Arithmetic.Begin(_contexts, table, quantizer);
        (_length, Symbols) = (0, 0);
        BeginRange();
    }

    private void BeginRange() => (_low, _bits, _range) = (0, -1, 510);

    internal void Write(int context, int value)
    {
        ref byte state = ref _contexts[context];
        uint other = H264Arithmetic.LowOf(state, _range);
        Symbols++;
        _range -= other;
        if ((state & 1) == value)
        {
            state = H264Arithmetic.AfterUsual(state);
            if (_range < 256)
                Shift(1);
            return;
        }

        _low += _range;
        _range = other;
        state = H264Arithmetic.AfterOther(state);
        Shift(BitOperations.LeadingZeroCount(other) - 23);
    }

    internal void WriteEven(int value)
    {
        Symbols++;
        _low <<= 1;
        if (value != 0)
            _low += _range;
        _bits++;
        Drain();
    }

    /// <summary>Writes samples as they are, after it was said that something ends.</summary>
    internal void WriteSamples(ReadOnlySpan<short> samples)
    {
        MakeRoom(samples.Length);
        foreach (short sample in samples)
            _data[_length++] = (byte)sample;
        BeginRange();
    }

    /// <summary>Says whether the slice ends, or samples follow as they are. The last bit that is written then ends the unit.</summary>
    internal void WriteEnd(bool isEnd)
    {
        Symbols++;
        _range -= 2;
        if (!isEnd)
        {
            if (_range < 256)
                Shift(1);
            return;
        }

        const int Below = 7;
        _low += _range;
        // What follows has to fit beside what waits.
        while (_bits >= 8)
            Emit();
        // Two bits decide where in the range the end is; the one behind them ends the unit.
        _low = _low << Below;
        _bits += Below;
        _low = (_low >> Below | 1) << Below;
        int count = _bits + Window - Below,
            fill = -count & 7;
        _low = _low >> Below << fill + Window;
        _bits = count + fill;
        while (_bits > 0)
            Emit();
    }

    private void Shift(int count)
    {
        _range <<= count;
        _low <<= count;
        _bits += count;
        Drain();
    }

    private void Drain()
    {
        const int Most = 40;
        if (_bits < Most)
            return;
        while (_bits >= 8)
            Emit();
    }

    // Writes the highest eight bits, above which there may be one that was carried over.
    private void Emit()
    {
        int below = Window + _bits - 8;
        ulong top = _low >> below;
        _low &= (1UL << below) - 1;
        _bits -= 8;
        if (top > 0xFF)
        {
            int at = _length - 1;
            for (; _data[at] == 0xFF; at--)
                _data[at] = 0;
            _data[at]++;
        }

        MakeRoom(1);
        _data[_length++] = (byte)top;
    }

    private void MakeRoom(int count)
    {
        if (_length + count > _data.Length)
            Array.Resize(ref _data, _data.Length * 2);
    }
}
