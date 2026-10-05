using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class LevelReaderTests
{
    private const int T = TileFormat.TileSize;

    // A horizontal ramp: red = x, opaque.
    private static TileSurface Ramp(TileStore store, int width, int height)
    {
        var surface = TileSurface.CreateUniform(
            new SizeI(width, height),
            TileFormat.Bgra8,
            0ul,
            store
        );
        using var writer = new SurfaceWriter(surface, store);
        var (tx, ty) = TileMath.TileCount(new SizeI(width, height));
        for (int j = 0; j < ty; j++)
        for (int i = 0; i < tx; i++)
        {
            var span = writer.GetTileSpan(new TileIndex(i, j));
            span.Clear();
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int gx = (i * T) + x;
                if (gx >= width || (j * T) + y >= height)
                    continue;
                int o = ((y * T) + x) * 4;
                span[o + 2] = (byte)Math.Min(255, gx);
                span[o + 3] = 255;
            }
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return done;
    }

    [Fact]
    public void AReadAtAPixelCentreIsExact()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        try
        {
            using var reader = new LevelReader(cache, LevelSource.Color(Ramp(store, 200, 4)), 0);

            var kind = reader.Sample(37.5, 1.5, out float r, out _, out _, out float a);

            Assert.Equal(SampleKind.Value, kind);
            Assert.Equal(37 / 255f, r);
            Assert.Equal(1f, a);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void BetweenTwoCentresTheReadIsTheirBlend()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        try
        {
            using var reader = new LevelReader(cache, LevelSource.Color(Ramp(store, 200, 4)), 0);

            reader.Sample(38.0, 1.5, out float r, out _, out _, out _);

            Assert.Equal(37.5 / 255.0, r, 5);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void PastTheEdgeAReadIsOutsideAndABlendFades()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        try
        {
            using var reader = new LevelReader(cache, LevelSource.Color(Ramp(store, 10, 4)), 0);

            Assert.Equal(SampleKind.Outside, reader.Read(10, 1, out _, out _, out _, out _));
            // Halfway between the last pixel and the outside: half its alpha, its own colour.
            reader.Sample(10.0, 1.5, out float r, out _, out _, out float a);
            Assert.Equal(0.5, a, 5);
            Assert.Equal(9 / 255.0, r, 5);
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void AZeroUniformTileIsReportedAsSuch()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        try
        {
            var empty = TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Bgra8, 0ul, store);
            using var reader = new LevelReader(cache, LevelSource.Color(empty), 0);

            Assert.Equal(SampleKind.ZeroUniform, reader.Read(3, 3, out _, out _, out _, out _));
        }
        finally
        {
            cache.Release();
        }
    }

    [Fact]
    public void AMaskReadsItsDefaultPastItsEdge()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        try
        {
            var surface = TileSurface.CreateUniform(new SizeI(4, 4), TileFormat.Alpha8, 0ul, store);
            using var reader = new LevelReader(cache, new LevelSource(surface, 255), 0);

            Assert.Equal(0, reader.SampleCoverage(1.5, 1.5));
            Assert.Equal(255, reader.SampleCoverage(10.5, 1.5));
        }
        finally
        {
            cache.Release();
        }
    }
}
