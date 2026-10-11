using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

/// <summary>
/// The predicate the clipboard's Select All fast path turns on. It decides whether a copy may skip
/// coverage weighting entirely, so a false positive silently ships the wrong pixels to another program:
/// these cases are the whole of its correctness argument. Everything here is tile-level by construction —
/// no case asserts a pixel loop, because the predicate must never run one.
/// </summary>
public sealed class MaskCoverageTests
{
    private const int T = TileFormat.TileSize;

    private static TileStore NewStore() => TileStore.CreateForTests(64L * 1024 * 1024);

    private static RectI Whole(SizeI size) => new(0, 0, size.Width, size.Height);

    [Fact]
    public void AMaskThatIsUniform255Everywhere_IsOpaqueOverTheWholeCanvas()
    {
        var size = new SizeI(2 * T, T);
        var mask = MaskSurface.CreateUniform(size, 255);

        Assert.True(MaskCoverage.IsUniformlyOpaque(mask, Whole(size)));
    }

    /// <summary>
    /// The case the v0.10a findings named as the one that must not take the fast path: uniform 255
    /// everywhere except a single tile, which itself is 255 at every pixel but one. A predicate that
    /// sampled a corner, or that trusted the first tile, or that asked the mask for its overall
    /// "is this all opaque" opinion rather than reading each tile, passes it and copies pixels the
    /// person did not select.
    /// </summary>
    [Fact]
    public void AMaskUniform255ExceptOneTile_IsNotOpaque()
    {
        var size = new SizeI(2 * T, T);
        var store = NewStore();
        var mask = MaskWithSecondTileDented(size, store, dent: 254);

        Assert.False(MaskCoverage.IsUniformlyOpaque(mask, Whole(size)));
    }

    /// <summary>
    /// Same mask, and the answer flips with the region: the dented tile is simply not in it. This is what
    /// makes the predicate worth having for an ordinary rectangular marquee and not only for Select All,
    /// and it fails any implementation that answers about the mask instead of about the region.
    /// </summary>
    [Fact]
    public void TheSameMask_IsOpaqueOverARegionThatExcludesTheDentedTile()
    {
        var size = new SizeI(2 * T, T);
        var store = NewStore();
        var mask = MaskWithSecondTileDented(size, store, dent: 254);

        Assert.True(MaskCoverage.IsUniformlyOpaque(mask, new RectI(0, 0, T, T)));
    }

    /// <summary>
    /// A region inside one opaque tile, touching neither its edges nor any neighbour — the partial-tile
    /// case, which must be answered from that tile's uniform value rather than refused for not being
    /// tile-aligned.
    /// </summary>
    [Fact]
    public void ARegionInsideASingleOpaqueTile_IsOpaque()
    {
        var size = new SizeI(2 * T, T);
        var mask = MaskSurface.CreateUniform(size, 255);

        Assert.True(MaskCoverage.IsUniformlyOpaque(mask, new RectI(3, 5, 17, 11)));
    }

    /// <summary>
    /// 254 is a real selection value — an antialiased or feathered edge lands here — and weighting by it
    /// is not the identity, so "uniform" alone is not the question. Only 255 is.
    /// </summary>
    [Fact]
    public void AMaskUniformlyJustBelow255_IsNotOpaque()
    {
        var size = new SizeI(T, T);
        var mask = MaskSurface.CreateUniform(size, 254);

        Assert.False(MaskCoverage.IsUniformlyOpaque(mask, Whole(size)));
    }

    /// <summary>
    /// Outside its own surface a mask reads as zero coverage, not as opaque (MaskPixelReader.At), so a
    /// region reaching past the edge is genuinely not uniformly covered. Asserted on all four sides,
    /// because a bounds check that tested only the origin or only the extent would pass half of them.
    /// </summary>
    [Theory]
    [InlineData(-1, 0, T, T)]
    [InlineData(0, -1, T, T)]
    [InlineData(0, 0, T + 1, T)]
    [InlineData(0, 0, T, T + 1)]
    public void ARegionReachingOutsideTheMask_IsNotOpaque(int x, int y, int w, int h)
    {
        var mask = MaskSurface.CreateUniform(new SizeI(T, T), 255);

        Assert.False(MaskCoverage.IsUniformlyOpaque(mask, new RectI(x, y, w, h)));
    }

    /// <summary>
    /// An empty region proves nothing about coverage, and the callers never have one — the clipboard
    /// reaches this predicate only after establishing a non-empty clip. Refusing it keeps a future caller
    /// from reading "true" as "the selection covers this".
    /// </summary>
    [Fact]
    public void AnEmptyRegion_IsNotOpaque()
    {
        var mask = MaskSurface.CreateUniform(new SizeI(T, T), 255);

        Assert.False(MaskCoverage.IsUniformlyOpaque(mask, default));
    }

    // Tile (0,0) uniform 255; tile (1,0) written pixel by pixel as 255 everywhere except its own first
    // pixel, so it is a genuine buffer-backed tile rather than an interned uniform one.
    private static MaskSurface MaskWithSecondTileDented(SizeI size, TileStore store, byte dent)
    {
        var basis = TileSurface.CreateUniform(size, TileFormat.Alpha8, 255ul, store);
        using var writer = new SurfaceWriter(basis, store);
        var span = writer.GetTileSpan(new TileIndex(1, 0));
        span.Fill(255);
        span[0] = dent;
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(surface);
    }
}
