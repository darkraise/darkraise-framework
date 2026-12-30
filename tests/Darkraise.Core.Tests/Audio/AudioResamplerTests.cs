using Darkraise.Audio;

namespace Darkraise.Tests.Audio;

public sealed class AudioResamplerTests
{
    [Theory]
    [InlineData(44_100, 48_000, 2)]
    [InlineData(48_000, 44_100, 1)]
    [InlineData(8000, 48_000, 1)]
    [InlineData(96_000, 48_000, 2)]
    [InlineData(37_801, 48_000, 1)]
    [InlineData(48_000, 11_025, 3)]
    [InlineData(192_000, 8000, 1)]
    public void A_tone_stays_where_it_is(int from, int to, int channels)
    {
        float[] source = Tone(from, from / 4, channels),
            expected = Tone(to, (int)Math.Ceiling(from / 4 * (double)to / from), channels);

        float[] all = Run(new AudioResampler(from, to, channels), channels, [source], 1000 * channels);

        Assert.Equal(expected.Length, all.Length);
        for (int i = 200 * channels; i < all.Length - 200 * channels; i++)
            Assert.InRange(all[i], expected[i] - 2e-4f, expected[i] + 2e-4f);
    }

    [Fact]
    public void How_the_sound_is_cut_makes_no_difference()
    {
        var random = new Random(1);
        float[] source = [.. Enumerable.Range(0, 2 * 5000).Select(_ => random.NextSingle() - .5f)];

        float[] whole = Run(new AudioResampler(44_100, 48_000, 2), 2, [source], 100_000),
            pieces = Run(new AudioResampler(44_100, 48_000, 2), 2, source.Chunk(2 * 37), 2 * 11);

        Assert.Equal(whole, pieces);
    }

    [Fact]
    public void What_the_lower_rate_cannot_hold_is_taken_out()
    {
        // 18 kHz, which would be heard as 1.95 kHz.
        float[] source = [.. Enumerable.Range(0, 24_000).Select(i => (float)Math.Sin(Math.Tau * 18_000 * i / 48_000))];

        float[] all = Run(new AudioResampler(48_000, 16_050, 1), 1, [source], 1000);

        Assert.All(all[300..^300], sample => Assert.InRange(sample, -2e-4f, 2e-4f));
    }

    [Fact]
    public void Wrong_use_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(0, 48_000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(48_000, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(48_000, 48_000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(int.MaxValue, 8000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(8, 48_000, 1));
        var resampler = new AudioResampler(44_100, 48_000, 2);
        Assert.Throws<ArgumentException>(() => resampler.Write(new float[3]));
        resampler.Finish();
        resampler.Finish();
        Assert.Throws<InvalidOperationException>(() => resampler.Write(new float[2]));
        Assert.Equal(0, resampler.Read(new float[100]));
    }

    private static float[] Tone(int rate, int frames, int channels) =>
        [
            .. Enumerable
                .Range(0, frames * channels)
                .Select(i => .7f * (float)Math.Sin(Math.Tau * (440 + 100 * (i % channels)) * (i / channels) / rate)),
        ];

    private static float[] Run(AudioResampler resampler, int channels, IEnumerable<float[]> source, int most)
    {
        var all = new List<float>();
        float[] part = new float[most];
        foreach (float[] samples in source)
        {
            resampler.Write(samples);
            Drain();
        }

        resampler.Finish();
        Drain();
        return [.. all];

        void Drain()
        {
            int count;
            while ((count = resampler.Read(part)) > 0)
                all.AddRange(part.AsSpan(0, count * channels));
        }
    }
}
