namespace Darkraise.Audio;

/// <summary>Figures that tell sounds apart: how bright one is, and how fast it dies away.</summary>
public static class SoundAnalysis
{
    private const int FftSize = 2048;

    /// <summary>
    /// The spectral centroid: the mean frequency of the clip's power, over Hann-windowed frames of 2048 samples that
    /// overlap by half, the channels mixed. Low for a thump, high for a hiss.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <returns>Hertz; 0 for silence.</returns>
    public static double CentroidHz(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ReadOnlySpan<float> mono = AudioEdits.ToMono(clip).Samples;
        var window = new float[FftSize];
        for (int i = 0; i < FftSize; i++)
            window[i] = (float)(0.5 - (0.5 * Math.Cos(2 * Math.PI * i / FftSize)));
        var fft = new Fft(FftSize);
        var re = new float[FftSize];
        var im = new float[FftSize];
        double weighted = 0;
        double total = 0;
        for (int start = -FftSize / 2; start < mono.Length; start += FftSize / 2)
        {
            for (int i = 0; i < FftSize; i++)
            {
                int at = start + i;
                re[i] = at >= 0 && at < mono.Length ? mono[at] * window[i] : 0;
                im[i] = 0;
            }

            fft.Forward(re, im);
            for (int k = 1; k < FftSize / 2; k++)
            {
                double power = ((double)re[k] * re[k]) + ((double)im[k] * im[k]);
                total += power;
                weighted += power * k;
            }
        }

        return total <= 0 ? 0 : weighted / total * clip.SampleRate / FftSize;
    }

    /// <summary>
    /// The decay time: from the loudest 5 ms of the clip to the last 5 ms within <paramref name="dropDb"/> of it. Short for
    /// a click, long for a bell; for a steady sound, what is left of it after its loudest moment.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="dropDb">How far the level falls, in decibels.</param>
    /// <returns>Seconds; 0 for silence.</returns>
    public static double DecaySeconds(AudioClip clip, double dropDb = 20)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int window = Math.Max(1, clip.SampleRate / 200);
        ReadOnlySpan<float> samples = clip.Samples;
        var energy = new double[((clip.FrameCount + window - 1) / window) + 1];
        for (int i = 0; i < samples.Length; i++)
            energy[i / clip.Channels / window] += (double)samples[i] * samples[i];
        int loudest = Array.IndexOf(energy, energy.Max());
        if (energy[loudest] <= 0)
            return 0;
        double floor = energy[loudest] * Math.Pow(10, -dropDb / 10);
        int last = Array.FindLastIndex(energy, e => e >= floor);
        return (double)(last - loudest) * window / clip.SampleRate;
    }

    /// <summary>How many samples are at full scale or past it: 0 for a sound that was not clipped.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The count, over all channels.</returns>
    public static int ClippedSamples(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int count = 0;
        foreach (float s in clip.Samples)
        {
            if (Math.Abs(s) >= 0.9999f)
                count++;
        }

        return count;
    }
}
