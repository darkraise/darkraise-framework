using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

public sealed class TileSurfaceTests
{
    [Fact]
    public void CreateUniform_AllTilesReportTheUniformValue_NoBuffersAllocated()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var s = TileSurface.CreateUniform(
            new SizeI(10_000, 10_000),
            TileFormat.Bgra8,
            0xFFFF0000ul,
            store
        );
        Assert.Equal((40, 40), (s.TilesX, s.TilesY));
        Assert.True(s.TryGetUniform(new TileIndex(39, 39), out var v));
        Assert.Equal(0xFFFF0000ul, v);
        Assert.Equal(0, store.Pool.ResidentBytes); // uniforms occupy no storage (doc 01)
    }

    [Fact]
    public void CreateUniform_FullWidthBgra16_GoesThroughInternTable()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var s = TileSurface.CreateUniform(
            new SizeI(512, 512),
            TileFormat.Bgra16,
            ulong.MaxValue,
            store
        );
        Assert.True(s.TryGetUniform(new TileIndex(0, 0), out var v));
        Assert.Equal(ulong.MaxValue, v);
        Assert.Equal(TileRefKind.InternedUniform, s.GetRef(new TileIndex(0, 0)).Kind);
    }

    [Fact]
    public void ReadTile_OnUniform_MaterializesFilledLease()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var s = TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Alpha8, 0x7Ful, store);
        using var lease = s.ReadTile(new TileIndex(0, 0));
        Assert.All(lease.Pixels.ToArray(), b => Assert.Equal(0x7F, b));
    }

    [Fact]
    public void SharedUniformPage_MakesLargeSurfacesCheap()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        // 32,768 px axis ceiling (FR-DOC-16) → 128×128 tiles → 4×4 pages, all one shared array
        var s = TileSurface.CreateUniform(new SizeI(32_768, 32_768), TileFormat.Bgra8, 0ul, store);
        Assert.Equal(16, s.Pages.Length);
        Assert.All(s.Pages, p => Assert.Same(s.Pages[0], p));
    }
}
