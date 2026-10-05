using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Primitives;

public sealed class GeometryTests
{
    [Fact]
    public void TileFormat_BytesPerTile_MatchesDoc01Table()
    {
        Assert.Equal(256 * 1024, TileFormat.Bgra8.BytesPerTile);
        Assert.Equal(512 * 1024, TileFormat.Bgra16.BytesPerTile);
        Assert.Equal(64 * 1024, TileFormat.Alpha8.BytesPerTile);
    }

    [Fact]
    public void RectI_Intersect_ClipsAndDetectsEmpty()
    {
        var a = new RectI(0, 0, 100, 100);
        var b = new RectI(50, 50, 100, 100);
        Assert.Equal(new RectI(50, 50, 50, 50), RectI.Intersect(a, b));
        Assert.True(RectI.Intersect(a, new RectI(200, 200, 10, 10)).IsEmpty);
    }

    [Fact]
    public void TileMath_TilesCovering_RoundsToTileGrid()
    {
        var tiles = TileMath.TilesCovering(new RectI(250, 250, 20, 20));
        Assert.Equal(4, tiles.Length); // straddles the 256-px boundary in x and y
        Assert.Contains(new TileIndex(0, 0), tiles);
        Assert.Contains(new TileIndex(1, 1), tiles);
    }
}
