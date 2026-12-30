using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// The mosaic as the interpolations see it: each sample times its colour's gain, the gains divided by the largest, so nothing
// clips, and the fraction dropped as LibRaw does. A finished row loses the gains again and gets its own samples back as they
// were stored. Safe to use from several threads.
internal sealed unsafe class BalancedMosaic
{
    // The most lanes of a vector: a pattern row repeats so far past its end that a load at any phase finds what it needs.
    private const int MaxLanes = 8;

    // A gain under this would leave too few levels to interpolate and could overflow when it is divided out.
    private const float LeastGain = 1f / 4096;

    private readonly RawPicture _picture;
    private readonly float[] _gains = [1, 1, 1];
    private readonly float[] _rowGains;
    private readonly float[] _inverses;
    private readonly int _rowLength;

    public BalancedMosaic(RawPicture picture, RawMosaic pattern, ReadOnlySpan<float> gains)
    {
        _picture = picture;
        Pattern = pattern;
        float most = MathF.Max(gains[0], MathF.Max(gains[1], gains[2]));
        for (int c = 0; c < 3; c++)
        {
            _gains[c] = Math.Clamp(gains[c] / most, LeastGain, 1);
            IsBalanced |= _gains[c] != 1;
        }

        _rowLength = pattern.Columns + MaxLanes;
        _rowGains = new float[pattern.Rows * _rowLength];
        for (int i = 0; i < _rowGains.Length; i++)
            _rowGains[i] = _gains[pattern.ColorAt(i % _rowLength, i / _rowLength)];
        _inverses = new float[3 + MaxLanes];
        for (int i = 0; i < _inverses.Length; i++)
            _inverses[i] = 1 / _gains[i % 3];
    }

    public RawMosaic Pattern { get; }

    public int Width => _picture.Width;

    public int Height => _picture.Height;

    // Whether a gain other than 1 is applied.
    public bool IsBalanced { get; }

    // Samples of one row from x on; those outside the picture are 0.
    public void ReadRow<TInt, TFloat>(int y, int x, int count, ushort* target)
        where TInt : unmanaged, IIntLane<TInt, TFloat>
        where TFloat : unmanaged, IFloatLane<TInt, TFloat>
    {
        var row = new Span<ushort>(target, count);
        int first = Math.Clamp(-x, 0, count);
        int end = y < 0 || y >= Height ? first : Math.Clamp(Width - x, first, count);
        row[..first].Clear();
        row[end..].Clear();
        if (end == first)
            return;

        _picture.Row(y).Slice(x + first, end - first).CopyTo(row[first..end]);
        if (!IsBalanced)
            return;

        int columns = Pattern.Columns;
        int phase = (x + first) % columns;
        fixed (float* gains = &_rowGains[y % Pattern.Rows * _rowLength])
        {
            int i = first;
            for (; i + TInt.Count <= end; i += TInt.Count)
            {
                TFloat scaled = TInt.ToFloat(TInt.Load(target + i)) * TFloat.Load(gains + phase);
                TInt.Store(TFloat.Truncate(scaled), target + i);
                phase = (phase + TInt.Count) % columns;
            }

            for (; i < end; i++)
            {
                target[i] = (ushort)(target[i] * gains[phase]);
                phase = (phase + 1) % columns;
            }
        }
    }

    // What ReadRow gives for one sample of a row of the picture.
    public int Sample(ReadOnlySpan<ushort> row, int x, int color) => IsBalanced ? (int)(row[x] * _gains[color]) : row[x];

    public ReadOnlySpan<ushort> StoredRow(int y) => _picture.Row(y);

    // Divides the gains out of one interpolated row and puts the stored samples back.
    public void Restore<TInt, TFloat>(int y, ushort* rgb)
        where TInt : unmanaged, IIntLane<TInt, TFloat>
        where TFloat : unmanaged, IFloatLane<TInt, TFloat>
    {
        if (!IsBalanced)
            return;

        const float Most = 65535;
        int count = Width * 3;
        fixed (float* inverses = _inverses)
        {
            TFloat half = TFloat.Splat(0.5f);
            TFloat most = TFloat.Splat(Most);
            int i = 0;
            for (; i + TInt.Count <= count; i += TInt.Count)
            {
                TFloat value = TInt.ToFloat(TInt.Load(rgb + i)) * TFloat.Load(inverses + i % 3);
                TInt.Store(TFloat.Truncate(TFloat.Min(value + half, most)), rgb + i);
            }

            for (; i < count; i++)
                rgb[i] = (ushort)MathF.Min(rgb[i] * inverses[i % 3] + 0.5f, Most);
        }

        fixed (ushort* stored = &MemoryMarshal.GetReference(StoredRow(y)))
        {
            for (int phase = 0; phase < Pattern.Columns; phase++)
            {
                int color = Pattern.ColorAt(phase, y);
                for (int x = phase; x < Width; x += Pattern.Columns)
                    rgb[x * 3 + color] = stored[x];
            }
        }
    }
}
