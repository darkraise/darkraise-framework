namespace Darkraise.Audio.Opus.Silk;

/// <summary>Brings sound of 8, 12 or 16 kHz to 48 kHz.</summary>
internal sealed class SilkResampler
{
    private const int OutputRate = 48;
    private const int BatchLength = 10;
    private const int Order = 8;

    private readonly int[] _state = new int[6];
    private readonly short[] _history = new short[Order];
    private readonly short[] _delayed = new short[16];
    private readonly short[] _doubled = new short[2 * 16 * BatchLength + Order];
    private int _rate;
    private int _delay;
    private int _step;

    internal void Begin(int rate)
    {
        _rate = rate;
        _delay = rate switch
        {
            8 => 0,
            12 => 4,
            _ => 7,
        };
        _step = (rate * 1000 << 15) / (OutputRate * 1000) << 2;
        while (SilkMath.Multiply(_step, OutputRate * 1000) < rate * 1000 << 1)
            _step++;
        Array.Clear(_state);
        Array.Clear(_history);
        Array.Clear(_delayed);
    }

    internal void CopyFrom(SilkResampler other)
    {
        (_rate, _delay, _step) = (other._rate, other._delay, other._step);
        other._state.CopyTo(_state, 0);
        other._history.CopyTo(_history, 0);
        other._delayed.CopyTo(_delayed, 0);
    }

    internal void Run(ReadOnlySpan<short> input, Span<short> target)
    {
        // One millisecond is behind, so that all rates are late by the same time.
        int first = _rate - _delay;
        input[..first].CopyTo(_delayed.AsSpan(_delay));
        Resample(_delayed.AsSpan(0, _rate), target);
        Resample(input[first..^_delay], target[OutputRate..]);
        input[^_delay..].CopyTo(_delayed);
    }

    private void Resample(ReadOnlySpan<short> input, Span<short> target)
    {
        ReadOnlySpan<short> filters = SilkTables.Interpolation;
        int at = 0;
        _history.CopyTo(_doubled, 0);
        while (true)
        {
            int count = Math.Min(input.Length, _rate * BatchLength);
            Double(input[..count], _doubled.AsSpan(Order));
            for (int place = 0; place < count << 17; place += _step)
            {
                int part = SilkMath.MultiplyLow(place & 0xFFFF, 12);
                ReadOnlySpan<short> own = _doubled.AsSpan(place >> 16, Order),
                    near = filters.Slice(part * 4, 4),
                    far = filters.Slice((11 - part) * 4, 4);
                int sum =
                    own[0] * near[0]
                    + own[1] * near[1]
                    + own[2] * near[2]
                    + own[3] * near[3]
                    + own[4] * far[3]
                    + own[5] * far[2]
                    + own[6] * far[1]
                    + own[7] * far[0];
                target[at++] = SilkMath.Clamp16(SilkMath.Round(sum, 15));
            }

            ReadOnlySpan<short> last = _doubled.AsSpan(count << 1, Order);
            input = input[count..];
            if (input.IsEmpty)
            {
                last.CopyTo(_history);
                return;
            }

            last.CopyTo(_doubled);
        }
    }

    private void Double(ReadOnlySpan<short> input, Span<short> target)
    {
        for (int i = 0; i < input.Length; i++)
        {
            int sample = input[i] << 10;
            target[2 * i] = Filter(_state.AsSpan(0, 3), sample, 1746, 14_986, 39_083 - 65_536);
            target[2 * i + 1] = Filter(_state.AsSpan(3, 3), sample, 6854, 25_769, 55_542 - 65_536);
        }
    }

    private static short Filter(Span<int> state, int sample, int a, int b, int c)
    {
        int step = SilkMath.MultiplyLow(sample - state[0], a),
            first = state[0] + step;
        state[0] = sample + step;
        step = SilkMath.MultiplyLow(first - state[1], b);
        int second = state[1] + step;
        state[1] = first + step;
        int rest = second - state[2];
        step = rest + SilkMath.MultiplyLow(rest, c);
        int third = state[2] + step;
        state[2] = second + step;
        return SilkMath.Clamp16(SilkMath.Round(third, 10));
    }
}
