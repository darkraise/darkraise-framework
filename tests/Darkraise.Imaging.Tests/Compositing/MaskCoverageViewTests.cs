using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class MaskCoverageViewTests
{
    private sealed class Fixed(byte value) : MaskCoverageView
    {
        public int Disposals;

        internal override byte Coverage8(int x, int y) => value;

        public override void Dispose() => Disposals++;
    }

    private static LayerMask Mask(bool enabled) =>
        new(MaskSurface.CreateUniform(new SizeI(8, 8), 0), 0, default, enabled, true);

    [Fact]
    public void AViewAnswersInsteadOfTheSurface()
    {
        var view = new Fixed(42);
        using (var cache = new MaskSampling.TileCache(Mask(enabled: true), view))
            Assert.Equal(42, cache.Coverage8(3, 3));
        Assert.Equal(1, view.Disposals);
    }

    [Fact]
    public void ADisabledMaskRevealsWhateverTheViewWouldSay()
    {
        using var cache = new MaskSampling.TileCache(Mask(enabled: false), new Fixed(42));
        Assert.Equal(255, cache.Coverage8(3, 3));
    }
}
