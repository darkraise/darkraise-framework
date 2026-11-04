using Darkraise.Imaging.Formats.Export;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Gif;

public sealed class FrameDelaysTests
{
    [Fact]
    public void Centiseconds_At30Fps_CarryTheRemainder()
    {
        int[] delays = FrameDelays.Centiseconds(30, 30f);

        Assert.Equal([3, 3, 4, 3, 3, 4], delays[..6]);
        Assert.Equal(100, delays.Sum());
    }

    [Theory]
    [InlineData(1, 25f)]
    [InlineData(48, 24f)]
    [InlineData(2374, 12.5f)]
    [InlineData(100, 50f)]
    public void Centiseconds_TotalStaysWithinOneCsOfTheIdealDuration(int frames, float fps)
    {
        double ideal = frames * 100.0 / fps;

        Assert.InRange((double)FrameDelays.Centiseconds(frames, fps).Sum(), ideal - 1, ideal + 1);
    }

    [Fact]
    public void Centiseconds_NeverGoBelowTwo()
    {
        Assert.All(FrameDelays.Centiseconds(120, 60f), d => Assert.True(d >= 2));
        Assert.All(FrameDelays.Centiseconds(10, 1000f), d => Assert.Equal(2, d));
    }

    [Fact]
    public void GifTooFast_IsTrueOnlyAboveFiftyFps()
    {
        Assert.False(FrameDelays.GifTooFast(30f));
        Assert.False(FrameDelays.GifTooFast(50f));
        Assert.True(FrameDelays.GifTooFast(50.5f));
        Assert.True(FrameDelays.GifTooFast(60f));
    }

    [Fact]
    public void Milliseconds_At30Fps_AlternateThirtyThreeAndThirtyFour()
    {
        int[] delays = FrameDelays.Milliseconds(48, 30f);

        Assert.Equal(1600, delays.Sum());
        Assert.All(delays, d => Assert.InRange(d, 33, 34));
        Assert.Equal([33, 34, 33], delays[..3]);
    }

    [Theory]
    [InlineData(10, 24f)]
    [InlineData(7, 10f)]
    [InlineData(1, 1f)]
    [InlineData(2374, 30f)]
    public void Milliseconds_TotalIsTheRoundedIdealDuration(int frames, float fps)
    {
        Assert.Equal(
            (int)Math.Round(frames * 1000.0 / fps, MidpointRounding.AwayFromZero),
            FrameDelays.Milliseconds(frames, fps).Sum()
        );
    }

    [Fact]
    public void Milliseconds_NeverGoBelowOne() => Assert.All(FrameDelays.Milliseconds(10, 5000f), d => Assert.True(d >= 1));

    [Fact]
    public void ZeroFramesGiveNoDelays_AndBadInputsAreRefused()
    {
        Assert.Empty(FrameDelays.Centiseconds(0, 30f));
        Assert.Empty(FrameDelays.Milliseconds(0, 30f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameDelays.Centiseconds(-1, 30f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameDelays.Centiseconds(1, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameDelays.Milliseconds(1, -2f));
    }
}
