using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>Filters over the frequencies of a window, which give the noise the shape of the sound in time (TNS).</summary>
internal sealed class AacShaping
{
    private const int MostOrder = 12;

    private readonly Filter[] _filters = [.. Enumerable.Range(0, 8 * 3).Select(_ => new Filter())];
    private int _count;

    internal bool TryRead(ref MpegBits bits, AacWindows windows)
    {
        Span<float> steps = stackalloc float[MostOrder];
        _count = 0;
        if (bits.Read(1) == 0)
            return true;
        bool isShort = windows.IsShort;
        for (int window = 0; window < (isShort ? 8 : 1); window++)
        {
            int filters = bits.Read(isShort ? 1 : 2);
            if (filters == 0)
                continue;
            int size = 3 + bits.Read(1),
                top = windows.Bands.Length - 1;
            for (int i = 0; i < filters; i++)
            {
                Filter filter = _filters[_count];
                int length = bits.Read(isShort ? 4 : 6),
                    order = bits.Read(isShort ? 3 : 5),
                    bottom = Math.Max(top - length, 0);
                (filter.Window, filter.Order) = (window, order);
                if (order > MostOrder)
                    return false;
                if (order > 0)
                {
                    _count++;
                    filter.IsDownward = bits.Read(1) != 0;
                    int stored = size - bits.Read(1),
                        limit = Math.Min(windows.ShapedBands, windows.BandCount);
                    (filter.From, filter.To) = (windows.Bands[Math.Min(bottom, limit)], windows.Bands[Math.Min(top, limit)]);
                    for (int j = 0; j < order; j++)
                    {
                        int value = bits.Read(stored) << (32 - stored) >> (32 - stored);
                        double range = (1 << (size - 1)) + (value < 0 ? 0.5 : -0.5);
                        steps[j] = (float)Math.Sin(value * Math.PI / 2 / range);
                    }

                    filter.Set(steps[..order]);
                }

                top = bottom;
            }
        }

        return !bits.IsOver;
    }

    internal void Apply(float[] spectrum, AacWindows windows)
    {
        foreach (Filter filter in _filters.AsSpan(0, _count))
            filter.Apply(spectrum.AsSpan(windows.IsShort ? filter.Window * 128 : 0));
    }

    private sealed class Filter
    {
        private readonly float[] _past = new float[MostOrder];

        internal int Window { get; set; }
        internal int Order { get; set; }
        internal int From { get; set; }
        internal int To { get; set; }
        internal bool IsDownward { get; set; }

        // From the steps of a lattice to the weights of the values before.
        internal void Set(ReadOnlySpan<float> steps)
        {
            Span<float> next = stackalloc float[MostOrder];
            for (int i = 0; i < steps.Length; i++)
            {
                for (int j = 0; j < i; j++)
                    next[j] = _past[j] + steps[i] * _past[i - 1 - j];
                next[..i].CopyTo(_past);
                _past[i] = steps[i];
            }
        }

        internal void Apply(Span<float> values)
        {
            int count = To - From,
                step = IsDownward ? -1 : 1,
                at = IsDownward ? To - 1 : From;
            for (int i = 0; i < count; i++, at += step)
            {
                float value = values[at];
                for (int j = 0; j < Math.Min(i, Order); j++)
                    value -= _past[j] * values[at - (j + 1) * step];
                values[at] = value;
            }
        }
    }
}
