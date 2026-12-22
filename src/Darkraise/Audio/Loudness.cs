namespace Darkraise.Audio;

/// <summary>How loud a clip is.</summary>
/// <param name="IntegratedLufs">
/// The integrated loudness of ITU-R BS.1770-4 in LUFS (K-weighted, gated at -70 LUFS and 10 LU under the ungated
/// level); negative infinity for silence.
/// </param>
/// <param name="PeakDbfs">The highest sample magnitude in dB of full scale; negative infinity for silence.</param>
/// <param name="RmsDbfs">The mean square level of all samples in dB of full scale.</param>
public sealed record LoudnessReport(double IntegratedLufs, double PeakDbfs, double RmsDbfs);

/// <summary>
/// Loudness as ITU-R BS.1770-4 measures it: each channel K-weighted (a high shelf of +4 dB from 1.7 kHz and a high pass
/// at 38 Hz, designed for the clip's own rate), mean square over blocks of 400 ms that overlap by 75 %, channels summed
/// with the weights of the standard (1 for the front channels, 1.41 for the surround ones of a 5.1 layout), then gated.
/// A clip shorter than one block is measured as one block.
/// </summary>
public static class Loudness
{
    /// <summary>Measures <paramref name="clip"/>.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The report.</returns>
    public static LoudnessReport Measure(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int channels = clip.Channels;
        int frames = clip.FrameCount;
        ReadOnlySpan<float> samples = clip.Samples;

        double peak = 0;
        double sumSquares = 0;
        foreach (float s in samples)
        {
            peak = Math.Max(peak, Math.Abs(s));
            sumSquares += (double)s * s;
        }

        double rms = samples.Length == 0 ? 0 : sumSquares / samples.Length;
        if (frames == 0 || peak == 0)
            return new LoudnessReport(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

        // Squared K-weighted samples, per channel, summed into steps of 100 ms.
        int step = Math.Max(1, clip.SampleRate / 10);
        int steps = (frames + step - 1) / step;
        var stepEnergy = new double[steps];
        for (int channel = 0; channel < channels; channel++)
        {
            double weight = Weight(channel, channels);
            if (weight == 0)
                continue;
            var shelf = KShelf(clip.SampleRate);
            var pass = KHighPass(clip.SampleRate);
            for (int frame = 0; frame < frames; frame++)
            {
                double x = samples[(frame * channels) + channel];
                double y = pass.Process(shelf.Process(x));
                stepEnergy[frame / step] += weight * y * y;
            }
        }

        // Blocks of four steps (400 ms), one step apart; a clip under a block is one block of what there is.
        var blocks = new List<double>();
        if (steps < 4)
        {
            blocks.Add(stepEnergy.Sum() / frames);
        }
        else
        {
            for (int start = 0; start + 4 <= steps; start++)
            {
                double energy = stepEnergy[start] + stepEnergy[start + 1] + stepEnergy[start + 2] + stepEnergy[start + 3];
                int blockFrames = Math.Min(frames, (start + 4) * step) - (start * step);
                blocks.Add(energy / blockFrames);
            }
        }

        double absolute = FromLufs(-70);
        List<double> loud = [.. blocks.Where(b => b > absolute)];
        if (loud.Count == 0)
            return new LoudnessReport(double.NegativeInfinity, ToDb(peak), ToPowerDb(rms));
        double relative = loud.Average() * Math.Pow(10, -1.0);
        List<double> gated = [.. loud.Where(b => b > relative)];
        double integrated = ToLufs(gated.Count == 0 ? loud.Average() : gated.Average());
        return new LoudnessReport(integrated, ToDb(peak), ToPowerDb(rms));
    }

    private static double Weight(int channel, int channels) =>
        channels == 6
            ? channel switch
            {
                3 => 0, // low-frequency effects are not counted
                4 or 5 => 1.41,
                _ => 1,
            }
            : 1;

    private static double ToLufs(double meanSquare) => -0.691 + (10 * Math.Log10(meanSquare));

    private static double FromLufs(double lufs) => Math.Pow(10, (lufs + 0.691) / 10);

    private static double ToDb(double amplitude) => amplitude <= 0 ? double.NegativeInfinity : 20 * Math.Log10(amplitude);

    private static double ToPowerDb(double power) => power <= 0 ? double.NegativeInfinity : 10 * Math.Log10(power);

    // The two stages of the K filter for any rate, from the analogue prototypes of the standard's 48 kHz coefficients
    // (the derivation libebur128 uses).
    private static Biquad KShelf(int rate)
    {
        const double f0 = 1681.974450955533;
        const double gain = 3.999843853973347;
        const double q = 0.7071752369554196;
        double k = Math.Tan(Math.PI * f0 / rate);
        double vh = Math.Pow(10, gain / 20);
        double vb = Math.Pow(vh, 0.4996667741545416);
        double a0 = 1 + (k / q) + (k * k);
        return new Biquad(
            (vh + (vb * k / q) + (k * k)) / a0,
            2 * ((k * k) - vh) / a0,
            (vh - (vb * k / q) + (k * k)) / a0,
            2 * ((k * k) - 1) / a0,
            (1 - (k / q) + (k * k)) / a0
        );
    }

    private static Biquad KHighPass(int rate)
    {
        const double f0 = 38.13547087602444;
        const double q = 0.5003270373238773;
        double k = Math.Tan(Math.PI * f0 / rate);
        double a0 = 1 + (k / q) + (k * k);
        return new Biquad(1, -2, 1, 2 * ((k * k) - 1) / a0, (1 - (k / q) + (k * k)) / a0);
    }

    private sealed class Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        private double _x1;
        private double _x2;
        private double _y1;
        private double _y2;

        public double Process(double x)
        {
            double y = (b0 * x) + (b1 * _x1) + (b2 * _x2) - (a1 * _y1) - (a2 * _y2);
            _x2 = _x1;
            _x1 = x;
            _y2 = _y1;
            _y1 = y;
            return y;
        }
    }
}
