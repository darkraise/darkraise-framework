namespace Darkraise.Audio;

/// <summary>The shape of a fade.</summary>
public enum FadeCurve
{
    /// <summary>The gain goes in a straight line.</summary>
    Linear,

    /// <summary>A quarter sine: equal power, which sounds even to the ear and suits a cross-fade.</summary>
    EqualPower,

    /// <summary>The square of a straight line: slow at the quiet end, as a level in decibels moves.</summary>
    Exponential,
}

/// <summary>What <see cref="AudioEdits.Normalize"/> did.</summary>
/// <param name="Clip">The normalised clip.</param>
/// <param name="Before">The loudness before.</param>
/// <param name="After">The loudness after.</param>
/// <param name="GainDb">The gain applied before the limiter.</param>
/// <param name="Limited">Whether the limiter had to hold peaks under the ceiling.</param>
public sealed record NormalizeResult(AudioClip Clip, LoudnessReport Before, LoudnessReport After, double GainDb, bool Limited);

/// <summary>Edits of a whole clip. Each returns a new clip and leaves the one given as it was.</summary>
public static class AudioEdits
{
    /// <summary>The frames from <paramref name="start"/> up to <paramref name="end"/>, clamped to the clip.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="start">The first frame kept.</param>
    /// <param name="end">The frame after the last kept.</param>
    /// <returns>The trimmed clip; empty when the range is.</returns>
    public static AudioClip Trim(AudioClip clip, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(clip);
        start = Math.Clamp(start, 0, clip.FrameCount);
        end = Math.Clamp(end, start, clip.FrameCount);
        return new AudioClip(
            clip.SampleRate,
            clip.Channels,
            clip.Samples.Slice(start * clip.Channels, (end - start) * clip.Channels).ToArray()
        );
    }

    /// <summary>
    /// The range of frames louder than <paramref name="thresholdDb"/>, widened by <paramref name="padding"/> on each side:
    /// the sound without the silence before and after it. A clip that is all silence gives an empty range at 0.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="thresholdDb">The level under which a sample is silence, in dB of full scale (-50 is typical).</param>
    /// <param name="padding">Kept on each side of the sound.</param>
    /// <returns>The first frame of the sound and the frame after its last.</returns>
    public static (int Start, int End) SoundBounds(AudioClip clip, double thresholdDb, TimeSpan padding)
    {
        ArgumentNullException.ThrowIfNull(clip);
        float threshold = (float)Math.Pow(10, thresholdDb / 20);
        ReadOnlySpan<float> samples = clip.Samples;
        int first = -1;
        int last = -1;
        for (int i = 0; i < samples.Length; i++)
        {
            if (Math.Abs(samples[i]) > threshold)
            {
                if (first < 0)
                    first = i / clip.Channels;
                last = i / clip.Channels;
            }
        }

        if (first < 0)
            return (0, 0);
        int frames = clip.FrameCount;
        long pad = (long)Math.Clamp(Math.Round(padding.TotalSeconds * clip.SampleRate), -frames, frames);
        int start = (int)Math.Clamp(first - pad, 0, frames);
        return (start, (int)Math.Clamp(last + 1 + pad, start, frames));
    }

    /// <summary>Fades the start in over <paramref name="fadeIn"/> frames and the end out over <paramref name="fadeOut"/>.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="fadeIn">Frames of the fade in; 0 for none.</param>
    /// <param name="fadeOut">Frames of the fade out; 0 for none.</param>
    /// <param name="curve">The shape of both fades.</param>
    /// <returns>The faded clip.</returns>
    public static AudioClip Fade(AudioClip clip, int fadeIn, int fadeOut, FadeCurve curve = FadeCurve.Linear)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int frames = clip.FrameCount;
        int channels = clip.Channels;
        fadeIn = Math.Clamp(fadeIn, 0, frames);
        fadeOut = Math.Clamp(fadeOut, 0, frames);
        float[] samples = clip.Samples.ToArray();
        for (int frame = 0; frame < fadeIn; frame++)
            Scale(samples, frame, channels, Gain(curve, (frame + 0.5) / fadeIn));
        for (int i = 0; i < fadeOut; i++)
            Scale(samples, frames - 1 - i, channels, Gain(curve, (i + 0.5) / fadeOut));
        return new AudioClip(clip.SampleRate, channels, samples);
    }

    /// <summary>Scales every sample by <paramref name="gainDb"/> decibels.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="gainDb">The gain; negative is quieter.</param>
    /// <returns>The louder or quieter clip; samples may pass full scale.</returns>
    public static AudioClip Amplify(AudioClip clip, double gainDb)
    {
        ArgumentNullException.ThrowIfNull(clip);
        float gain = (float)Math.Pow(10, gainDb / 20);
        float[] samples = clip.Samples.ToArray();
        for (int i = 0; i < samples.Length; i++)
            samples[i] *= gain;
        return new AudioClip(clip.SampleRate, clip.Channels, samples);
    }

    /// <summary>
    /// Holds every peak at or under <paramref name="ceilingDb"/> with a look-ahead limiter: the gain falls smoothly over
    /// about <paramref name="window"/> before a peak and comes back after it, so no sample is clipped.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="ceilingDb">The highest level a sample may reach, in dB of full scale.</param>
    /// <param name="window">How long the gain takes to move; 5 ms when null.</param>
    /// <returns>The limited clip, and whether any gain was reduced.</returns>
    public static (AudioClip Clip, bool Limited) Limit(AudioClip clip, double ceilingDb, TimeSpan? window = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int frames = clip.FrameCount;
        int channels = clip.Channels;
        float ceiling = (float)Math.Pow(10, ceilingDb / 20);
        ReadOnlySpan<float> source = clip.Samples;
        var need = new float[frames];
        bool any = false;
        for (int frame = 0; frame < frames; frame++)
        {
            float peak = 0;
            for (int c = 0; c < channels; c++)
                peak = Math.Max(peak, Math.Abs(source[(frame * channels) + c]));
            need[frame] = peak > ceiling ? ceiling / peak : 1;
            any |= peak > ceiling;
        }

        if (!any)
            return (clip, false);

        // The lowest gain needed within the reach of each frame, then its mean over the same reach: every frame averaged
        // into a frame's gain is at most the gain that frame needs, so the result never passes the ceiling.
        TimeSpan span = window ?? TimeSpan.FromMilliseconds(5);
        int reach = (int)Math.Clamp(span.TotalSeconds * clip.SampleRate, 1, frames);
        float[] lowest = SlidingMinimum(need, reach);
        var prefix = new double[frames + 1];
        for (int i = 0; i < frames; i++)
            prefix[i + 1] = prefix[i] + lowest[i];
        float[] samples = source.ToArray();
        for (int frame = 0; frame < frames; frame++)
        {
            int from = Math.Max(0, frame - reach);
            int to = (int)Math.Min(frames, (long)frame + reach + 1);
            float gain = (float)((prefix[to] - prefix[from]) / (to - from));
            gain = Math.Min(gain, need[frame]);
            for (int c = 0; c < channels; c++)
                samples[(frame * channels) + c] *= gain;
        }

        return (new AudioClip(clip.SampleRate, channels, samples), true);
    }

    /// <summary>
    /// Brings the clip's integrated loudness to <paramref name="targetLufs"/>, then limits peaks to
    /// <paramref name="ceilingDb"/>. A clip that is silent, or whose loudness is no finite number, is returned as it is.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="targetLufs">The loudness wanted: -14 to -16 LUFS for music, around -18 to -23 for effects and dialogue.</param>
    /// <param name="ceilingDb">The highest peak allowed, in dB of full scale; -1 by default.</param>
    /// <returns>What was done.</returns>
    public static NormalizeResult Normalize(AudioClip clip, double targetLufs, double ceilingDb = -1)
    {
        ArgumentNullException.ThrowIfNull(clip);
        LoudnessReport before = Loudness.Measure(clip);
        if (!double.IsFinite(before.IntegratedLufs))
            return new NormalizeResult(clip, before, before, 0, false);
        double gain = targetLufs - before.IntegratedLufs;
        (AudioClip limited, bool wasLimited) = Limit(Amplify(clip, gain), ceilingDb);
        return new NormalizeResult(limited, before, Loudness.Measure(limited), gain, wasLimited);
    }

    /// <summary>The clip with its channels mixed down to one.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>A mono clip; the clip itself when it is mono already.</returns>
    public static AudioClip ToMono(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Channels == 1)
            return clip;
        ReadOnlySpan<float> source = clip.Samples;
        var samples = new float[clip.FrameCount];
        for (int frame = 0; frame < samples.Length; frame++)
        {
            float sum = 0;
            for (int c = 0; c < clip.Channels; c++)
                sum += source[(frame * clip.Channels) + c];
            samples[frame] = sum / clip.Channels;
        }

        return new AudioClip(clip.SampleRate, 1, samples);
    }

    private static void Scale(float[] samples, int frame, int channels, float gain)
    {
        for (int c = 0; c < channels; c++)
            samples[(frame * channels) + c] *= gain;
    }

    private static float Gain(FadeCurve curve, double t) =>
        curve switch
        {
            FadeCurve.EqualPower => (float)Math.Sin(t * Math.PI / 2),
            FadeCurve.Exponential => (float)(t * t),
            _ => (float)t,
        };

    // The minimum of values[i - reach .. i + reach] for each i, in one pass with a queue of candidate indices.
    private static float[] SlidingMinimum(float[] values, int reach)
    {
        int n = values.Length;
        var result = new float[n];
        var queue = new int[n];
        int head = 0;
        int tail = 0;
        int next = 0;
        for (int i = 0; i < n; i++)
        {
            int right = (int)Math.Min(n - 1, (long)i + reach);
            while (next <= right)
            {
                while (tail > head && values[queue[tail - 1]] >= values[next])
                    tail--;
                queue[tail++] = next++;
            }

            while (queue[head] < i - reach)
                head++;
            result[i] = values[queue[head]];
        }

        return result;
    }
}
