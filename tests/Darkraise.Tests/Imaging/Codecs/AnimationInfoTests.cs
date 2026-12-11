using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class AnimationInfoTests
{
    private static ImageInfo Info(AnimationInfo animation) =>
        new()
        {
            FormatId = "png",
            Width = 4,
            Height = 3,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
            FrameCount = 2,
            Animation = animation,
        };

    [Fact]
    public void Equal_DelayListsInDifferentInstances_AreEqualAndHashAlike()
    {
        var a = new AnimationInfo
        {
            LoopCount = 3,
            FrameDelays = new List<TimeSpan> { TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1.5) },
        };
        var b = new AnimationInfo
        {
            LoopCount = 3,
            FrameDelays = new[] { TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1.5) },
        };
        var c = new AnimationInfo
        {
            LoopCount = 3,
            FrameDelays = new[] { TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1.6) },
        };
        var d = new AnimationInfo
        {
            LoopCount = 2,
            FrameDelays = new[] { TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1.5) },
        };

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(Info(a), Info(b));
        Assert.Equal(Info(a).GetHashCode(), Info(b).GetHashCode());
        Assert.False(a.Equals(c));
        Assert.NotEqual(Info(a), Info(c));
        Assert.False(a.Equals(d));
    }

    [Theory]
    [InlineData(1, 0, 100_000L)]
    [InlineData(1, 3, 3_333_333L)]
    [InlineData(1, 256, 39_063L)]
    [InlineData(65535, 1, 655_350_000_000L)]
    [InlineData(0, 0, 0L)]
    public void TicksFrom_RoundsToNearestTick(int num, int den, long ticks) =>
        Assert.Equal(ticks, AnimationInfo.TicksFrom((ushort)num, (ushort)den));

    [Fact]
    public void ImageInfo_AnimationDefaultsToNull()
    {
        var info = new ImageInfo
        {
            FormatId = "png",
            Width = 1,
            Height = 1,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
        };

        Assert.Null(info.Animation);
    }

    [Fact]
    public void NegativeLoopCount_Throws_AndDelaysAreCopied()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationInfo { LoopCount = -1, FrameDelays = [] });
        var delays = new List<TimeSpan> { TimeSpan.FromSeconds(1) };

        var info = new AnimationInfo { LoopCount = 0, FrameDelays = delays };
        delays[0] = TimeSpan.Zero;

        Assert.Equal([TimeSpan.FromSeconds(1)], info.FrameDelays);
    }
}
