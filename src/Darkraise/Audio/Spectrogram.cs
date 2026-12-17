namespace Darkraise.Audio;

/// <summary>
/// The spectrum of a clip over time: for each of <see cref="Columns"/> moments, the level of each of <see cref="Rows"/>
/// frequency bands, in dB of full scale. The bands are spaced evenly on a logarithmic scale from
/// <see cref="MinFrequency"/> to <see cref="MaxFrequency"/>, row 0 the lowest. <see cref="Average"/> is the spectrum of
/// the whole clip on the same bands.
/// </summary>
public sealed class Spectrogram
{
    private readonly float[] _levels;

    private Spectrogram(int columns, int rows, double minFrequency, double maxFrequency, float[] levels, float[] average)
    {
        Columns = columns;
        Rows = rows;
        MinFrequency = minFrequency;
        MaxFrequency = maxFrequency;
        _levels = levels;
        Average = average;
    }

    /// <summary>The moments, left to right.</summary>
    public int Columns { get; }

    /// <summary>The frequency bands, low to high.</summary>
    public int Rows { get; }

    /// <summary>The lowest frequency shown, in hertz.</summary>
    public double MinFrequency { get; }

    /// <summary>The highest frequency shown: half the sample rate.</summary>
    public double MaxFrequency { get; }

    /// <summary>The whole clip's level per band, in dB of full scale.</summary>
    public IReadOnlyList<float> Average { get; }

    /// <summary>The level of band <paramref name="row"/> at moment <paramref name="column"/>, in dB of full scale.</summary>
    /// <param name="column">The moment, from 0.</param>
    /// <param name="row">The band, from 0 (lowest).</param>
    /// <returns>The level; -120 or lower is silence.</returns>
    public float Level(int column, int row) => _levels[(row * Columns) + column];

    /// <summary>The frequency at the centre of band <paramref name="row"/>.</summary>
    /// <param name="row">The band.</param>
    /// <returns>Hertz.</returns>
    public double FrequencyOf(int row) => MinFrequency * Math.Pow(MaxFrequency / MinFrequency, (row + 0.5) / Rows);

    /// <summary>
    /// Computes the spectrogram of <paramref name="clip"/>, its channels mixed: a Hann-windowed FFT of
    /// <paramref name="fftSize"/> frames centred on each column, each band the strongest bin inside it (or the bin nearest
    /// its centre, for a band narrower than a bin).
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="columns">The moments; at least 1.</param>
    /// <param name="rows">The bands; at least 1.</param>
    /// <param name="fftSize">The window, a power of two from 64 to 65536.</param>
    /// <param name="minFrequency">The lowest frequency shown, in hertz.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The spectrogram.</returns>
    public static Spectrogram Compute(
        AudioClip clip,
        int columns,
        int rows,
        int fftSize = 2048,
        double minFrequency = 20,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        if (fftSize < 64 || fftSize > 65536 || (fftSize & (fftSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(fftSize), "The window is a power of two from 64 to 65536.");

        double nyquist = clip.SampleRate / 2.0;
        minFrequency = Math.Clamp(minFrequency, 1, nyquist / 2);
        int bins = fftSize / 2;
        double binHz = clip.SampleRate / (double)fftSize;

        // Each band's range of bins.
        var bandFirst = new int[rows];
        var bandLast = new int[rows];
        for (int row = 0; row < rows; row++)
        {
            double low = minFrequency * Math.Pow(nyquist / minFrequency, (double)row / rows);
            double high = minFrequency * Math.Pow(nyquist / minFrequency, (double)(row + 1) / rows);
            int first = (int)Math.Ceiling(low / binHz);
            int last = (int)Math.Floor(high / binHz);
            if (last < first)
                first = last = (int)Math.Round(Math.Sqrt(low * high) / binHz);
            bandFirst[row] = Math.Clamp(first, 1, bins - 1);
            bandLast[row] = Math.Clamp(last, bandFirst[row], bins - 1);
        }

        var window = new float[fftSize];
        double windowSum = 0;
        for (int i = 0; i < fftSize; i++)
        {
            window[i] = (float)(0.5 - (0.5 * Math.Cos(2 * Math.PI * i / fftSize)));
            windowSum += window[i];
        }

        // A full-scale sine reads 0 dB: its bin holds half the window's sum.
        double reference = windowSum / 2;
        var fft = new Fft(fftSize);
        var re = new float[fftSize];
        var im = new float[fftSize];
        var power = new double[bins];
        var averagePower = new double[bins];
        var levels = new float[columns * rows];
        ReadOnlySpan<float> samples = clip.Samples;
        int channels = clip.Channels;
        int frames = clip.FrameCount;
        for (int column = 0; column < columns; column++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long centre = frames <= 1 ? 0 : (long)((column + 0.5) * frames / columns);
            long start = centre - (fftSize / 2);
            for (int i = 0; i < fftSize; i++)
            {
                long frame = start + i;
                float value = 0;
                if (frame >= 0 && frame < frames)
                {
                    for (int c = 0; c < channels; c++)
                        value += samples[(int)(frame * channels) + c];
                    value /= channels;
                }

                re[i] = value * window[i];
                im[i] = 0;
            }

            fft.Forward(re, im);
            for (int k = 0; k < bins; k++)
            {
                power[k] = ((double)re[k] * re[k]) + ((double)im[k] * im[k]);
                averagePower[k] += power[k];
            }

            for (int row = 0; row < rows; row++)
            {
                double strongest = 0;
                for (int k = bandFirst[row]; k <= bandLast[row]; k++)
                    strongest = Math.Max(strongest, power[k]);
                levels[(row * columns) + column] = Db(strongest, reference);
            }
        }

        var average = new float[rows];
        for (int row = 0; row < rows; row++)
        {
            double strongest = 0;
            for (int k = bandFirst[row]; k <= bandLast[row]; k++)
                strongest = Math.Max(strongest, averagePower[k] / columns);
            average[row] = Db(strongest, reference);
        }

        return new Spectrogram(columns, rows, minFrequency, nyquist, levels, average);
    }

    private static float Db(double power, double reference) =>
        power <= 0 ? -160 : (float)Math.Max(-160, 10 * Math.Log10(power / (reference * reference)));
}

/// <summary>A radix-2 complex FFT of a fixed size, in place.</summary>
internal sealed class Fft
{
    private readonly int _size;
    private readonly int[] _reverse;
    private readonly float[] _cos;
    private readonly float[] _sin;

    public Fft(int size)
    {
        _size = size;
        int bits = System.Numerics.BitOperations.Log2((uint)size);
        _reverse = new int[size];
        for (int i = 0; i < size; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
                r |= ((i >> b) & 1) << (bits - 1 - b);
            _reverse[i] = r;
        }

        _cos = new float[size / 2];
        _sin = new float[size / 2];
        for (int i = 0; i < size / 2; i++)
        {
            _cos[i] = (float)Math.Cos(2 * Math.PI * i / size);
            _sin[i] = (float)Math.Sin(2 * Math.PI * i / size);
        }
    }

    // X[k] = sum x[n] exp(-2 pi i n k / N).
    public void Forward(float[] re, float[] im)
    {
        for (int i = 0; i < _size; i++)
        {
            int j = _reverse[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int size = 2; size <= _size; size <<= 1)
        {
            int half = size >> 1;
            int step = _size / size;
            for (int start = 0; start < _size; start += size)
            {
                for (int j = 0; j < half; j++)
                {
                    float wc = _cos[j * step];
                    float ws = -_sin[j * step];
                    int p = start + j;
                    int q = p + half;
                    float tr = (re[q] * wc) - (im[q] * ws);
                    float ti = (re[q] * ws) + (im[q] * wc);
                    re[q] = re[p] - tr;
                    im[q] = im[p] - ti;
                    re[p] += tr;
                    im[p] += ti;
                }
            }
        }
    }
}
