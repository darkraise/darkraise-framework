using Darkraise.Audio;

namespace Darkraise.Tests.Audio;

public sealed class WaveformPeaksTests
{
    [Fact]
    public void EachColumn_HoldsTheMinimumAndMaximumOfItsFrames()
    {
        // 10 columns of 64 frames each; column c peaks at c/10 and dips to -c/20.
        float[] samples = new float[640];
        for (int c = 0; c < 10; c++)
        {
            samples[c * 64 + 7] = c / 10f;
            samples[c * 64 + 50] = -c / 20f;
        }

        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream(samples, 1), 10);

        Assert.Equal(1, peaks.Lanes);
        Assert.Equal(10, peaks.Columns);
        Assert.Equal(640, peaks.FrameCount);
        for (int c = 0; c < 10; c++)
        {
            Assert.Equal(c / 10f, peaks.Maximum(0)[c]);
            Assert.Equal(-c / 20f, peaks.Minimum(0)[c]);
        }
    }

    [Fact]
    public void StereoFiles_GetALanePerChannel()
    {
        float[] samples = new float[2 * 100];
        for (int f = 0; f < 100; f++)
        {
            samples[2 * f] = 0.5f;
            samples[2 * f + 1] = -0.25f;
        }

        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream(samples, 2), 4);

        Assert.Equal(2, peaks.Lanes);
        Assert.All(peaks.Maximum(0).ToArray(), value => Assert.Equal(0.5f, value));
        Assert.All(peaks.Minimum(1).ToArray(), value => Assert.Equal(-0.25f, value));
    }

    [Fact]
    public void MoreThanTwoChannels_AreOneLaneOfTheirEnvelope()
    {
        float[] samples = new float[6 * 8];
        for (int f = 0; f < 8; f++)
        {
            samples[6 * f + 2] = 0.75f;
            samples[6 * f + 5] = -0.5f;
        }

        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream(samples, 6), 2);

        Assert.Equal(1, peaks.Lanes);
        Assert.Equal([0.75f, 0.75f], peaks.Maximum(0).ToArray());
        Assert.Equal([-0.5f, -0.5f], peaks.Minimum(0).ToArray());
    }

    [Fact]
    public void AStreamOfUnknownLength_IsSpreadOverTheColumnsOnceRead()
    {
        float[] samples = new float[3000];
        samples[2999] = 1;

        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream(samples, 1, knownLength: false), 3);

        Assert.Equal(3000, peaks.FrameCount);
        Assert.Equal([0f, 0f, 1f], peaks.Maximum(0).ToArray());
    }

    [Fact]
    public void FewerFramesThanColumns_RepeatTheFrameUnderEachColumn()
    {
        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream([0.1f, 0.2f], 1), 4);

        Assert.Equal([0.1f, 0.1f, 0.2f, 0.2f], peaks.Maximum(0).ToArray());
    }

    [Fact]
    public void AnEmptyStream_IsFlat()
    {
        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream([], 2), 5);

        Assert.Equal(0, peaks.FrameCount);
        Assert.All(peaks.Maximum(1).ToArray(), value => Assert.Equal(0f, value));
    }

    [Fact]
    public void ALongStream_KeepsItsPeaks()
    {
        // A million frames make the blocks merge many times; the one loud frame stays in its column.
        float[] samples = new float[1_000_000];
        samples[999_999] = -0.9f;
        samples[123_456] = 0.8f;

        WaveformPeaks peaks = WaveformPeaks.Compute(new MemoryStream(samples, 1), 100);

        Assert.Equal(0.8f, peaks.Maximum(0)[12]);
        Assert.Equal(-0.9f, peaks.Minimum(0)[99]);
        Assert.Equal(0.8f, peaks.Maximum(0).ToArray().Max());
    }

    [Fact]
    public void Cancelling_StopsTheRead()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            WaveformPeaks.Compute(new MemoryStream(new float[10], 1), 2, cancelled.Token)
        );
    }

    [Fact]
    public void Columns_MustBePositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveformPeaks.Compute(new MemoryStream([], 1), 0));
    }

    private sealed class MemoryStream(float[] samples, int channels, bool knownLength = true)
        : AudioStream(new AudioStreamInfo("Test", 1000, channels, knownLength ? samples.Length / channels : null, null, null))
    {
        private int _frame;

        protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
        {
            int frames = Math.Min(destination.Length / channels, samples.Length / channels - _frame);
            samples.AsSpan(_frame * channels, frames * channels).CopyTo(destination);
            _frame += frames;
            return frames;
        }

        protected override long SeekFrames(long frame, CancellationToken cancellationToken) => _frame = (int)frame;
    }
}
