using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopSourcePyramidTests
{
    [Fact]
    public void LevelZero_IsTheSourceItself()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        using var lease = pyramid.GetTile(
            0,
            new TileIndex(0, 0),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0x40, lease.Pixels[0]);
        Assert.Equal(0x80, lease.Pixels[1]);
        Assert.Equal(0xC0, lease.Pixels[2]);
    }

    [Fact]
    public void ADownsampledLevel_AveragesItsChildren()
    {
        // A 2x2 checker of 0 and 255 must average to 128 (+/- rounding) one level up.
        using var h = DevelopTestHarness.WithCheckerSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        using var lease = pyramid.GetTile(
            1,
            new TileIndex(0, 0),
            TestContext.Current.CancellationToken
        );
        Assert.InRange(lease.Pixels[0], 126, 130);
    }

    [Fact]
    public void RepeatedGets_HitTheCacheRatherThanRebuilding()
    {
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        pyramid.GetTile(1, new TileIndex(0, 0), TestContext.Current.CancellationToken).Dispose();
        int after = pyramid.BuildCount;
        pyramid.GetTile(1, new TileIndex(0, 0), TestContext.Current.CancellationToken).Dispose();
        Assert.Equal(after, pyramid.BuildCount);
    }

    [Fact]
    public void LevelsSurviveAcrossPlanChanges()
    {
        // The whole point of the pyramid: nothing about a parameter change may invalidate it, because
        // a scrub changes parameters on every frame and rebuilding here would restore the 250 ms cost.
        //
        // This case checks a pyramid the publish never touches. The stronger version -- a real publish
        // against the very pyramid the provider renders from -- is
        // DevelopCompositeProviderTests.AParameterChange_DoesNotRebuildTheSourcePyramid.
        using var h = DevelopTestHarness.WithSolidSource(512, 512, 0x40, 0x80, 0xC0);
        using var pyramid = h.CreateSourcePyramid();
        pyramid.GetTile(2, new TileIndex(0, 0), TestContext.Current.CancellationToken).Dispose();
        int after = pyramid.BuildCount;

        h.PublishParameterChange(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 2 },
            }
        );

        pyramid.GetTile(2, new TileIndex(0, 0), TestContext.Current.CancellationToken).Dispose();
        Assert.Equal(after, pyramid.BuildCount);
    }
}
