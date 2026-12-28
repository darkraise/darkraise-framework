namespace Darkraise.Audio.Encoders;

/// <summary>Finds how much noise each band of a window hides.</summary>
internal sealed class BandHearing
{
    // How far below a sound noise is not heard, as a part of its energy.
    private const float Hidden = .00126f;

    // How much more noise than in the window before is allowed, so that it is not heard before a sound begins.
    private const float MostGrowth = 2;

    // Loud bands get a little less noise than the same distance everywhere would give them.
    private const float Evenness = .8f;

    private readonly Scale _long;
    private readonly Scale _short;
    private readonly float[] _before = new float[64];
    private bool _wasShort;

    /// <param name="longBands">Where the bands of a long window begin, and where the last one ends.</param>
    /// <param name="shortBands">The same for a short window.</param>
    /// <param name="rate">Samples per second.</param>
    internal BandHearing(short[] longBands, short[] shortBands, int rate)
    {
        _long = new Scale(longBands, rate, SoundFrames.Length);
        _short = new Scale(shortBands, rate, SoundFrames.ShortLength);
    }

    /// <summary>Gives for each band of each window, 64 to a window, one over the noise it hides.</summary>
    /// <param name="spectrum">The windows behind each other.</param>
    /// <param name="isShort">Whether they are eight short ones.</param>
    /// <param name="count">How many bands of them are wanted.</param>
    /// <param name="weights">Gets the result.</param>
    internal void Run(ReadOnlySpan<float> spectrum, bool isShort, int count, Span<float> weights)
    {
        Scale scale = isShort ? _short : _long;
        Span<float> hidden = stackalloc float[64];
        if (isShort != _wasShort)
            Array.Fill(_before, float.MaxValue);
        _wasShort = isShort;
        for (int window = 0; window < (isShort ? SoundFrames.ShortCount : 1); window++)
        {
            ReadOnlySpan<float> own = spectrum[(window * SoundFrames.ShortLength)..];
            for (int band = 0; band < count; band++)
                hidden[band] = Energy(own[scale.Bands[band]..scale.Bands[band + 1]]);
            for (int band = 1; band < count; band++)
                hidden[band] = Math.Max(hidden[band], hidden[band - 1] * scale.Rising[band]);
            for (int band = count - 2; band >= 0; band--)
                hidden[band] = Math.Max(hidden[band], hidden[band + 1] * scale.Falling[band + 1]);
            for (int band = 0; band < count; band++)
            {
                float all = Math.Max(hidden[band] * Hidden, scale.Quiet[band]),
                    now = Math.Max(Math.Min(all, _before[band] * MostGrowth), all * .01f);
                _before[band] = all;
                weights[window * 64 + band] = MathF.Pow(now, -Evenness);
            }
        }
    }

    internal static float Energy(ReadOnlySpan<float> values)
    {
        float sum = 0;
        foreach (float value in values)
            sum += value * value;
        return sum;
    }

    /// <summary>Where a frequency is on the scale of hearing, which has about 25 steps.</summary>
    internal static double Bark(double hertz) => 13.3 * Math.Atan(.00076 * hertz) + 3.5 * Math.Atan(Math.Pow(hertz / 7500, 2));

    /// <summary>What hearing makes of the bands of a kind of window.</summary>
    private sealed class Scale
    {
        internal Scale(short[] bands, int rate, int length)
        {
            int count = bands.Length - 1;
            Bands = bands;
            (Rising, Falling, Quiet) = (new float[count], new float[count], new float[count]);
            for (int i = 0; i < count; i++)
            {
                double step = i == 0 ? 0 : Bark(Middle(i)) - Bark(Middle(i - 1));
                Rising[i] = (float)Math.Pow(10, -1.5 * step);
                Falling[i] = (float)Math.Pow(10, -3 * step);
                double quiet = Enumerable.Range(bands[i], bands[i + 1] - bands[i]).Min(at => Threshold(ToHertz(at + .5)));
                // The energy of a sound of so many decibels, where the greatest that fits has 96, in the measure of the transform.
                Quiet[i] = (float)(Math.Pow(10, (quiet - 9) / 10) * length * 2 * length);
            }

            double ToHertz(double at) => at * rate / 2 / length;
            double Middle(int band) => ToHertz((bands[band] + bands[band + 1]) / 2.0);
        }

        internal short[] Bands { get; }

        /// <summary>How much of a band's sound hides noise in the next one above.</summary>
        internal float[] Rising { get; }

        /// <summary>How much of a band's sound hides noise in the next one below.</summary>
        internal float[] Falling { get; }

        /// <summary>What is not heard in silence.</summary>
        internal float[] Quiet { get; }

        private static double Threshold(double hertz)
        {
            double at = Math.Max(hertz, 20) / 1000;
            return Math.Min(70, 3.64 * Math.Pow(at, -.8) - 6.5 * Math.Exp(-.6 * Math.Pow(at - 3.3, 2)) + .001 * Math.Pow(at, 4));
        }
    }
}
