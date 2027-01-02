using Darkraise.Audio;

namespace Darkraise.Tests.Audio;

public sealed class AudioClipTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(1000L)]
    public void A_stream_longer_than_an_array_is_refused_and_not_cut_short(long? told)
    {
        Assert.Throws<AudioLimitExceededException>(() =>
            AudioClip.Read(new Ramp(1000, told), 1 << 20, 2 * 999, CancellationToken.None)
        );
        Assert.Equal(1000, AudioClip.Read(new Ramp(1000, told), 1 << 20, 2 * 1000, CancellationToken.None).FrameCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1000L)]
    public void The_cap_of_frames_is_the_most_that_a_stream_may_have(long? told)
    {
        Assert.Throws<AudioLimitExceededException>(() => AudioClip.Read(new Ramp(1000, told), 999));
        Assert.Equal(1000, AudioClip.Read(new Ramp(1000, told), 1000).FrameCount);
        Assert.Equal(0, AudioClip.Read(new Ramp(0, null), 0).FrameCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1000L)]
    public void A_negative_cap_of_frames_is_refused(long? told) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioClip.Read(new Ramp(1000, told), -1));

    [Fact]
    public void No_cap_of_frames_is_too_great()
    {
        AudioClip clip = AudioClip.Read(new Ramp(100_000, null), long.MaxValue);

        Assert.Equal((100_000, 99_999f), (clip.FrameCount, clip.Samples[^1]));
    }

    private sealed class Ramp(int frames, long? told) : AudioStream(new AudioStreamInfo("PCM", 48_000, 2, told, null, null))
    {
        private int _frame;

        protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
        {
            int count = Math.Min(destination.Length / 2, frames - _frame);
            for (int i = 0; i < 2 * count; i++)
                destination[i] = _frame + i / 2;
            _frame += count;
            return count;
        }

        protected override long SeekFrames(long frame, CancellationToken cancellationToken) =>
            _frame = (int)Math.Min(frame, frames);
    }
}
