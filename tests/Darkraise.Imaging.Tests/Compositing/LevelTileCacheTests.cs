using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class LevelTileCacheTests
{
    private const int T = TileFormat.TileSize;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TileSurface Painted(
        TileStore store,
        SizeI size,
        Func<int, int, (byte B, byte G, byte R, byte A)> pixel
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tx, ty) = TileMath.TileCount(size);
        for (int y0 = 0; y0 < ty; y0++)
        for (int x0 = 0; x0 < tx; x0++)
        {
            var span = writer.GetTileSpan(new TileIndex(x0, y0));
            span.Clear();
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int gx = (x0 * T) + x,
                    gy = (y0 * T) + y;
                if (gx >= size.Width || gy >= size.Height)
                    continue;
                var (b, g, r, a) = pixel(gx, gy);
                int i = ((y * T) + x) * 4;
                span[i] = b;
                span[i + 1] = g;
                span[i + 2] = r;
                span[i + 3] = a;
            }
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return done;
    }

    [Fact]
    public void ExtentHalvesRoundingUp()
    {
        Assert.Equal(1000, LevelTileCache.Extent(1000, 0));
        Assert.Equal(500, LevelTileCache.Extent(1000, 1));
        Assert.Equal(63, LevelTileCache.Extent(1001, 4));
    }

    [Fact]
    public void AnOpaqueEdgeDoesNotDarkenAgainstTransparency()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        // Opaque red on the left half of each 2x2 block, transparent black on the right.
        var surface = Painted(
            store,
            new SizeI(T, T),
            (x, _) =>
                x % 2 == 0
                    ? ((byte)0, (byte)0, (byte)255, (byte)255)
                    : ((byte)0, (byte)0, (byte)0, (byte)0)
        );
        var cache = new LevelTileCache(store);
        try
        {
            using var lease = cache.GetTile(LevelSource.Color(surface), 1, new TileIndex(0, 0), Ct);

            // Premultiplied: colour stays pure red, alpha halves. A straight average would give red 128.
            Assert.Equal(0, lease.Pixels[0]);
            Assert.Equal(0, lease.Pixels[1]);
            Assert.Equal(255, lease.Pixels[2]);
            Assert.Equal(128, lease.Pixels[3]);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void PixelsPastTheSurfaceEdgeAverageInTheOutsideValue()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        // 3 px wide, opaque white: the level-1 pixel at x = 1 covers x = 2 (white) and x = 3 (past the edge).
        var surface = Painted(store, new SizeI(3, 2), (_, _) => (255, 255, 255, 255));
        var cache = new LevelTileCache(store);
        try
        {
            using var lease = cache.GetTile(LevelSource.Color(surface), 1, new TileIndex(0, 0), Ct);
            int i = 1 * 4;
            Assert.Equal(255, lease.Pixels[i + 2]);
            Assert.Equal(128, lease.Pixels[i + 3]);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void AUniformSourceStaysUniformAtEveryLevel()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        ulong white = 0xFFFF_FFFFul;
        var surface = TileSurface.CreateUniform(
            new SizeI(4 * T, 4 * T),
            TileFormat.Bgra8,
            white,
            store
        );
        var cache = new LevelTileCache(store);
        try
        {
            Assert.True(
                cache.TryGetUniform(LevelSource.Color(surface), 2, new TileIndex(0, 0), out ulong v)
            );
            Assert.Equal(white, v);
            Assert.Equal(0, cache.BuildCount);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void AUniformSourceOfOddSizeAveragesItsLastColumnWithTheOutside()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var size = new SizeI(301, 301);
        var uniform = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0xFFFF_FFFFul, store);
        var painted = Painted(store, size, (_, _) => (255, 255, 255, 255));
        var cache = new LevelTileCache(store);
        try
        {
            using var shortcut = cache.GetTile(
                LevelSource.Color(uniform),
                1,
                new TileIndex(0, 0),
                Ct
            );
            using var built = cache.GetTile(LevelSource.Color(painted), 1, new TileIndex(0, 0), Ct);

            // Level 1 is 151 wide: its pixel x = 150 covers source x = 300 and x = 301, past the edge.
            Assert.Equal(128, shortcut.Pixels[(150 * 4) + 3]);
            int extent = LevelTileCache.Extent(301, 1);
            for (int y = 0; y < extent; y++)
            {
                int row = y * T * 4;
                Assert.True(
                    shortcut
                        .Pixels.Slice(row, extent * 4)
                        .SequenceEqual(built.Pixels.Slice(row, extent * 4)),
                    $"row {y} differs"
                );
            }
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void ATileIsBuiltOnceAndServedFromTheCacheAfterwards()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var surface = Painted(store, new SizeI(2 * T, 2 * T), (x, y) => ((byte)x, (byte)y, 7, 255));
        var cache = new LevelTileCache(store);
        try
        {
            using (cache.GetTile(LevelSource.Color(surface), 1, new TileIndex(0, 0), Ct)) { }
            using (cache.GetTile(LevelSource.Color(surface), 1, new TileIndex(0, 0), Ct)) { }

            Assert.Equal(1, cache.BuildCount);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void AMaskAveragesTowardItsDefaultPastItsEdge()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var maskSurface = TileSurface.CreateUniform(new SizeI(1, 1), TileFormat.Alpha8, 0ul, store);
        var mask = new Darkraise.Imaging.Documents.LayerMask(
            MaskSurface.FromSurface(maskSurface),
            255,
            default,
            true,
            true
        );
        var cache = new LevelTileCache(store);
        try
        {
            using var lease = cache.GetTile(LevelSource.Mask(mask), 1, new TileIndex(0, 0), Ct);
            // One hidden pixel and three default-revealed ones: (0 + 255 * 3 + 2) / 4 = 191.
            Assert.Equal(191, lease.Pixels[0]);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void TheLastReleaseReturnsEveryBuiltTile()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var surface = Painted(store, new SizeI(2 * T, 2 * T), (x, y) => ((byte)x, (byte)y, 7, 255));
        long before = store.Pool.ResidentBytes;
        var cache = new LevelTileCache(store);
        cache.Retain();
        using (cache.GetTile(LevelSource.Color(surface), 1, new TileIndex(0, 0), Ct)) { }

        cache.Release();
        Assert.False(cache.IsFreed);
        cache.Release();

        Assert.True(cache.IsFreed);
        Assert.Equal(before, store.Pool.ResidentBytes);
    }
}
