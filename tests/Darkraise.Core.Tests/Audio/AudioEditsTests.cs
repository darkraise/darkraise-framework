using Darkraise.Audio;

namespace Darkraise.Tests.Audio;

public sealed class AudioEditsTests
{
    private const int Rate = 48_000;

    // The tone at which BS.1770 calibrates the meter: at full scale, one front channel measures -3.01 LUFS.
    private const double FullScale = -3.01;
    private static readonly double s_surround = 10 * Math.Log10(1.41);

    [Theory]
    [InlineData(5, "FFFSS")]
    [InlineData(6, "FFFLSS")]
    [InlineData(7, "FFFLFSS")]
    [InlineData(8, "FFFLFFSS")]
    [InlineData(2, "FF")]
    public void Channels_count_by_their_place(int channels, string places)
    {
        for (int channel = 0; channel < channels; channel++)
        {
            double loudness = Loudness.Measure(Tone(channels, channel, Rate, Rate, 997)).IntegratedLufs;

            if (places[channel] == 'L')
                Assert.Equal(double.NegativeInfinity, loudness);
            else
                Assert.Equal(FullScale + (places[channel] == 'S' ? s_surround : 0), loudness, 0.02);
        }
    }

    [Theory]
    [InlineData(60, 10)]
    [InlineData(1000, 100)]
    [InlineData(2000, 440)]
    [InlineData(3000, 440)]
    [InlineData(3363, 440)]
    public void Clips_of_few_samples_a_second_have_a_loudness(int rate, double hertz)
    {
        AudioClip clip = AudioEdits.Amplify(Tone(1, 0, rate, 4 * rate, hertz), -12);

        NormalizeResult normal = AudioEdits.Normalize(clip, -23);

        Assert.InRange(normal.Before.IntegratedLufs, -20, -12);
        Assert.Equal(-23, normal.After.IntegratedLufs, 0.1);
    }

    [Fact]
    public void A_clip_without_a_loudness_is_left_alone()
    {
        float[] samples = new float[Rate];
        samples[100] = float.PositiveInfinity;
        samples[200] = 0.5f;

        AudioClip clip = new(Rate, 1, samples);

        Assert.Same(clip, AudioEdits.Normalize(clip, -23).Clip);
    }

    [Fact]
    public void A_block_that_is_not_whole_does_not_count()
    {
        AudioClip tone = Tone(1, 0, Rate, 24_000, 997);
        float[] samples = tone.Samples.ToArray();
        // Behind the last whole block of 400 ms.
        samples.AsSpan(19_200).Fill(1);

        double whole = Loudness.Measure(AudioEdits.Trim(tone, 0, 19_200)).IntegratedLufs,
            longer = Loudness.Measure(AudioEdits.Trim(new AudioClip(Rate, 1, samples), 0, 19_201)).IntegratedLufs,
            shorter = Loudness.Measure(AudioEdits.Trim(tone, 0, 9_600)).IntegratedLufs;

        Assert.Equal(whole, longer);
        Assert.Equal(FullScale, shorter, 0.05);
    }

    [Fact]
    public void Bounds_with_any_padding_stay_within_the_clip()
    {
        float[] samples = new float[Rate];
        samples.AsSpan(20_000, 1000).Fill(0.5f);
        AudioClip clip = new(Rate, 1, samples);

        Assert.Equal((19_952, 21_048), AudioEdits.SoundBounds(clip, -40, TimeSpan.FromMilliseconds(1)));
        Assert.Equal((0, Rate), AudioEdits.SoundBounds(clip, -40, TimeSpan.FromHours(13)));
        Assert.Equal((0, Rate), AudioEdits.SoundBounds(clip, -40, TimeSpan.MaxValue));
        Assert.Equal((20_048, 20_952), AudioEdits.SoundBounds(clip, -40, TimeSpan.FromMilliseconds(-1)));
        (int start, int end) = AudioEdits.SoundBounds(clip, -40, TimeSpan.MinValue);
        Assert.True(start == end && start is >= 0 and <= Rate, $"{start} to {end}");
    }

    [Fact]
    public void A_limiter_with_any_window_holds_the_ceiling()
    {
        float[] samples = new float[1000];
        samples.AsSpan().Fill(0.1f);
        samples[500] = 1;

        foreach (TimeSpan window in (TimeSpan[])[TimeSpan.Zero, TimeSpan.FromHours(1), TimeSpan.MaxValue])
        {
            (AudioClip clip, bool isLimited) = AudioEdits.Limit(new AudioClip(Rate, 1, samples), -12, window);

            Assert.True(isLimited);
            Assert.InRange(clip.Samples[500], 0.24f, 0.2513f);
            Assert.InRange(clip.Samples[0], 0.02f, 0.1001f);
        }
    }

    private static AudioClip Tone(int channels, int channel, int rate, int frames, double hertz)
    {
        float[] samples = new float[frames * channels];
        for (int i = 0; i < frames; i++)
            samples[i * channels + channel] = (float)Math.Sin(Math.Tau * hertz * i / rate);
        return new AudioClip(rate, channels, samples);
    }
}
