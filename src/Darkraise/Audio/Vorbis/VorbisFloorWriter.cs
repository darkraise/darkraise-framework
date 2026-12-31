using Darkraise.Audio.Encoders;

namespace Darkraise.Audio.Vorbis;

/// <summary>
/// Tells how loud the noise of a window may be (a floor of type 1): a curve through points in the middle of bands, each told as what it
/// differs by from the line between its neighbours.
/// </summary>
internal sealed class VorbisFloorWriter
{
    // A step is 4 of the 256 of the format's scale, about 2 dB.
    private const int Multiplier = 4,
        Range = 64,
        RangeBits = 6,
        // The first points have a part of their own, and later ones share it.
        FirstPoints = 3,
        SecondPoints = 8,
        SecondShare = 2,
        ThirdShare = 4;

    private const double StepsPerDecade = 256 / 7.0;

    private static readonly float[] s_levels =
    [
        .. Enumerable.Range(0, 256).Select(i => (float)Math.Pow(10, (i - 255) / StepsPerDecade)),
    ];

    private readonly int _half;
    private readonly int[] _x;
    private readonly int[] _sorted;
    private readonly int[] _low;
    private readonly int[] _high;

    // For each point the band around it; the ends of the spectrum have those next to them.
    private readonly int[] _bands;
    private readonly int[] _wanted;
    private readonly int[] _final;
    private readonly bool[] _isBent;

    /// <param name="rate">Samples per second.</param>
    /// <param name="half">How many frequencies the window has.</param>
    /// <param name="bandCount">How many bands: 11 and a multiple of 4.</param>
    internal VorbisFloorWriter(int rate, int half, int bandCount)
    {
        _half = half;
        Bands = MakeBands(rate, half, bandCount);
        // The middle one first, and then those between two that are known.
        var order = new List<int>();
        var ranges = new Queue<(int From, int To)>([(0, bandCount)]);
        while (ranges.TryDequeue(out (int From, int To) range))
        {
            if (range.From == range.To)
                continue;
            int middle = (range.From + range.To) / 2;
            order.Add(middle);
            ranges.Enqueue((range.From, middle));
            ranges.Enqueue((middle + 1, range.To));
        }

        _x = [0, half, .. order.Select(band => (Bands[band] + Bands[band + 1]) / 2)];
        _bands = [0, bandCount - 1, .. order];
        _sorted = [.. Enumerable.Range(0, _x.Length).OrderBy(i => _x[i])];
        (_low, _high) = (new int[_x.Length], new int[_x.Length]);
        for (int i = 2; i < _x.Length; i++)
        {
            (int low, int high) = (0, 1);
            for (int j = 0; j < i; j++)
            {
                if (_x[j] < _x[i] && _x[j] > _x[low])
                    low = j;
                if (_x[j] > _x[i] && _x[j] < _x[high])
                    high = j;
            }

            (_low[i], _high[i]) = (low, high);
        }

        (_wanted, _final, _isBent) = (new int[_x.Length], new int[_x.Length], new bool[_x.Length]);
        Points = new int[_x.Length];
        Curve = new float[half];
    }

    /// <summary>Where the bands begin, and where the last one ends.</summary>
    internal short[] Bands { get; }

    /// <summary>What is told of each point.</summary>
    internal int[] Points { get; }

    /// <summary>The curve that a decoder draws from the points.</summary>
    internal float[] Curve { get; }

    private static short[] MakeBands(int rate, int half, int count)
    {
        const int LeastWidth = 4;
        short[] bands = new short[count + 1];
        double end = BandHearing.Bark(rate / 2.0);
        for (int i = 1; i < count; i++)
        {
            double from = BandHearing.Bark(ToHertz(bands[i - 1])),
                next = from + (end - from) / (count - i + 1);
            int at = bands[i - 1] + LeastWidth;
            while (at < half - LeastWidth * (count - i) && BandHearing.Bark(ToHertz(at + .5)) < next)
                at++;
            bands[i] = (short)at;
        }

        bands[count] = (short)half;
        return bands;

        double ToHertz(double at) => at * rate / 2 / half;
    }

    /// <summary>Finds the points of a curve.</summary>
    /// <param name="levels">How high it should be in each band.</param>
    internal void Set(ReadOnlySpan<float> levels)
    {
        for (int i = 0; i < _x.Length; i++)
        {
            double step = (255 + StepsPerDecade * Math.Log10(Math.Max(levels[_bands[i]], 1e-9))) / Multiplier;
            _wanted[i] = (int)Math.Clamp(Math.Round(step), 0, Range - 1);
        }

        (Points[0], Points[1]) = (_final[0], _final[1]) = (_wanted[0], _wanted[1]);
        Array.Clear(_isBent);
        _isBent[0] = _isBent[1] = true;
        for (int i = 2; i < _x.Length; i++)
        {
            (int low, int high) = (_low[i], _high[i]);
            int expected = Between(_x[low], _final[low], _x[high], _final[high], _x[i]),
                more = _wanted[i] - expected;
            // One step beside the line is not worth its bits.
            if (Math.Abs(more) <= 1)
            {
                (Points[i], _final[i]) = (0, expected);
                continue;
            }

            int up = Range - expected,
                room = 2 * Math.Min(up, expected);
            Points[i] =
                more > 0
                    ? 2 * more < room
                        ? 2 * more
                        : more + expected
                    : -2 * more - 1 < room
                        ? -2 * more - 1
                        : up - more - 1;
            _final[i] = _wanted[i];
            _isBent[low] = _isBent[high] = _isBent[i] = true;
        }

        Draw();
    }

    private void Draw()
    {
        int before = _sorted[0];
        foreach (int i in _sorted.AsSpan(1))
        {
            if (!_isBent[i])
                continue;
            DrawLine(_x[before], _final[before] * Multiplier, _x[i], _final[i] * Multiplier);
            before = i;
        }
    }

    private static int Between(int x0, int y0, int x1, int y1, int x)
    {
        int part = Math.Abs(y1 - y0) * (x - x0) / (x1 - x0);
        return y1 < y0 ? y0 - part : y0 + part;
    }

    private void DrawLine(int x0, int y0, int x1, int y1)
    {
        int width = x1 - x0,
            step = (y1 - y0) / width,
            rest = Math.Abs(y1 - y0) - Math.Abs(step) * width,
            error = 0,
            y = y0;
        Curve[x0] = s_levels[y];
        for (int x = x0 + 1; x < x1; x++)
        {
            y += step;
            error += rest;
            if (error >= width)
            {
                error -= width;
                y += y1 < y0 ? -1 : 1;
            }

            Curve[x] = s_levels[y];
        }
    }

    /// <summary>Describes the floor in the head of the sound.</summary>
    /// <param name="bits">Where to.</param>
    /// <param name="books">The number of the codes for the first points, before those for the later ones.</param>
    internal void WriteHeader(VorbisBitWriter bits, int books)
    {
        int count = _x.Length - 2,
            third = (count - FirstPoints - SecondPoints) / ThirdShare;
        bits.Write(1, 16);
        bits.Write((uint)(FirstPoints + SecondPoints / SecondShare + third), 5);
        for (int i = 0; i < FirstPoints; i++)
            bits.Write(0, 4);
        for (int i = 0; i < SecondPoints / SecondShare; i++)
            bits.Write(1, 4);
        for (int i = 0; i < third; i++)
            bits.Write(2, 4);
        ReadOnlySpan<int> shares = [1, SecondShare, ThirdShare];
        for (int i = 0; i < (third > 0 ? 3 : 2); i++)
        {
            bits.Write((uint)shares[i] - 1, 3);
            bits.Write(0, 2);
            bits.Write((uint)(books + i + 1), 8);
        }

        bits.Write(Multiplier - 1, 2);
        int size = VorbisBits.ILog(_half - 1);
        bits.Write((uint)size, 4);
        foreach (int x in _x.AsSpan(2))
            bits.Write((uint)x, size);
    }

    // How often each number comes in the parts, as counted in music, and those behind hardly ever.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> FirstCounts =>
    [
        1207, 1, 1, 588, 263, 705, 203, 698, 136, 1061, 86, 1155, 53, 1288, 33, 860, 18, 690, 9, 371, 7, 240, 3, 244, 3, 35, 4, 15,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<ushort> SecondCounts =>
    [
        3978, 1, 1, 775, 362, 1129, 283, 1418, 226, 308, 183, 251, 162, 175, 138, 170, 104, 85, 67, 68, 30, 41, 17, 8, 8, 4, 5,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<ushort> ThirdCounts =>
        [7232, 1, 1, 875, 543, 346, 256, 120, 123, 46, 158, 12, 268, 3, 13];

    /// <summary>The codes for the points, which <see cref="WriteHeader"/> names.</summary>
    internal static EncoderBook[] Books { get; } = [MakeBook(FirstCounts), MakeBook(SecondCounts), MakeBook(ThirdCounts)];

    private static EncoderBook MakeBook(ReadOnlySpan<ushort> counts)
    {
        double[] own = new double[Range];
        for (int i = 0; i < Range; i++)
            own[i] = i < counts.Length ? counts[i] : .5 + i / 1000.0;
        return EncoderBook.WithNumbers(1, own);
    }

    internal void Write(VorbisBitWriter bits)
    {
        bits.Write((uint)Points[0], RangeBits);
        bits.Write((uint)Points[1], RangeBits);
        for (int i = 2; i < Points.Length; i++)
        {
            int book =
                i < 2 + FirstPoints ? 0
                : i < 2 + FirstPoints + SecondPoints ? 1
                : 2;
            Books[book].WriteEntry(bits, Points[i]);
        }
    }
}
