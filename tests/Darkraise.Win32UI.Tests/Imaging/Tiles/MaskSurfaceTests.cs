using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

public sealed class MaskSurfaceTests
{
    [Fact]
    public void CreateUniform_ProducesAlpha8SurfaceWithCoverage()
    {
        var mask = MaskSurface.CreateUniform(new SizeI(300, 300), coverage: 128);
        Assert.Equal(TileFormat.Alpha8, mask.Surface.Format);
        Assert.Equal(new SizeI(300, 300), mask.Size);
        Assert.True(mask.Surface.TryGetUniform(new TileIndex(1, 1), out var v));
        Assert.Equal(128ul, v);
    }

    [Fact]
    public void FromSurface_RejectsNonAlpha8()
    {
        var bgra = TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Bgra8, 0ul);
        Assert.Throws<ArgumentException>(() => MaskSurface.FromSurface(bgra));
        var alpha = TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Alpha8, 255ul);
        Assert.Same(alpha, MaskSurface.FromSurface(alpha).Surface);
    }
}
