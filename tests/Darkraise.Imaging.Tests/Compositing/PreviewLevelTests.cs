using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using H = Darkraise.Imaging.Tests.Compositing.PreviewCompositeHarness;

namespace Darkraise.Imaging.Tests.Compositing;

// The reference averages the opaque level-0 composite in straight 8-bit steps; the draft averages each layer
// in premultiplied steps and composites afterwards. Each rounds once per level to its own integer grid, and the
// two orders only agree up to that rounding, which is where the first unit comes from; the float composite's
// final quantisation adds a second, so aligned content may differ by 2. Partial alpha under a non-Normal mode,
// or a soft edge over white, makes compositing and averaging not commute by up to one more unit, as does the
// bilinear placement of an offset that is not a whole level pixel: those cases may differ by 3.
public sealed class PreviewLevelTests
{
    private static readonly SizeI Canvas = new(1024, 1024);

    private static (byte, byte, byte, byte) Gradient(int x, int y) =>
        ((byte)(x / 4), (byte)(y / 4), (byte)((x + y) / 8), 255);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnOpaqueLayerMatchesTheDerivedPyramid(int level)
    {
        var h = H.Create();
        var baseline = H.Revision(
            Canvas,
            false,
            new RasterLayer(H.Common(1), h.Paint(Canvas, Gradient), default)
        );
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, level, new TileIndex(0, 0));

        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, level, new TileIndex(0, 0))) <= 2);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void AHalfTransparentLayerOverAnOpaqueOneStaysClose()
    {
        var h = H.Create();
        var bottom = new RasterLayer(H.Common(1), h.Paint(Canvas, Gradient), default);
        var top = new RasterLayer(
            H.Common(2, BlendMode.Multiply),
            h.Paint(Canvas, (x, y) => ((byte)(255 - (x / 4)), 200, 40, 128)),
            default
        );
        var baseline = H.Revision(Canvas, false, bottom, top);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 2, new TileIndex(0, 0));

        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, 2, new TileIndex(0, 0))) <= 3);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void ANonAlignedOffsetLandsWithinTolerance()
    {
        var h = H.Create();
        var white = new RasterLayer(
            H.Common(1),
            TileSurface.CreateUniform(Canvas, TileFormat.Bgra8, 0xFFFF_FFFFul, h.Store),
            default
        );
        var ramp = new RasterLayer(
            H.Common(2),
            h.Paint(
                new SizeI(600, 600),
                (x, y) => ((byte)(x * 255 / 600), (byte)(y * 255 / 600), 90, 255)
            ),
            new PointI(13, 7)
        );
        var baseline = H.Revision(Canvas, false, white, ramp);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 2, new TileIndex(0, 0));

        // Level-2 pixels whose 4x4 footprint straddles the layer's edge blend it with white by a different
        // weighting in each path; everything else must agree.
        bool Interior(int x, int y) =>
            x * 4 >= 13 + 4 && x * 4 + 4 <= 613 - 4 && y * 4 >= 7 + 4 && y * 4 + 4 <= 607 - 4;
        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, 2, new TileIndex(0, 0)), Interior) <= 3);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void ASoftEdgeOverWhiteDoesNotDarken()
    {
        var h = H.Create();
        var white = new RasterLayer(
            H.Common(1),
            TileSurface.CreateUniform(Canvas, TileFormat.Bgra8, 0xFFFF_FFFFul, h.Store),
            default
        );
        // Opaque red whose right edge falls mid-block at every level: columns 0..100 opaque, the rest clear.
        var red = new RasterLayer(
            H.Common(2),
            h.Paint(
                new SizeI(256, 256),
                (x, _) =>
                    x <= 100
                        ? ((byte)0, (byte)0, (byte)255, (byte)255)
                        : ((byte)0, (byte)0, (byte)0, (byte)0)
            ),
            default
        );
        var baseline = H.Revision(Canvas, false, white, red);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 2, new TileIndex(0, 0));

        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, 2, new TileIndex(0, 0))) <= 3);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void AMaskAtLevelTwoMatchesTheDerivedPyramid()
    {
        var h = H.Create();
        var mask = new LayerMask(
            MaskSurface.FromSurface(
                AlphaOnly(h, new SizeI(1024, 1024), (x, _) => (byte)(x < 512 ? 255 : 0))
            ),
            0,
            default,
            true,
            true
        );
        var layer = new RasterLayer(H.Common(1, mask: mask), h.Paint(Canvas, Gradient), default);
        var baseline = H.Revision(Canvas, false, layer);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 2, new TileIndex(0, 0));

        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, 2, new TileIndex(0, 0))) <= 2);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void AnUnlinkedMaskAtANonAlignedOffsetLandsWithinTolerance()
    {
        var h = H.Create();
        var mask = new LayerMask(
            MaskSurface.FromSurface(
                AlphaOnly(h, new SizeI(600, 600), (x, _) => (byte)(x < 300 ? 255 : 0))
            ),
            0,
            new PointI(13, 7),
            true,
            false
        );
        var layer = new RasterLayer(H.Common(1, mask: mask), h.Paint(Canvas, Gradient), default);
        var baseline = H.Revision(Canvas, false, layer);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 2, new TileIndex(0, 0));

        // Level-2 pixels whose footprint straddles one of the mask's edges (x = 13, 313, 613; y = 7, 607) mix
        // revealed and hidden by different weightings in each path; everything else must agree.
        static bool Near(int v, int line) => Math.Abs((v * 4) + 2 - line) < 8;
        bool Interior(int x, int y) =>
            !(Near(x, 13) || Near(x, 313) || Near(x, 613) || Near(y, 7) || Near(y, 607));
        Assert.True(H.MaxDelta(drawn, H.Derive(baseline, 2, new TileIndex(0, 0)), Interior) <= 2);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void SixteenBitIdentityPreviewMatchesTheNormalPath()
    {
        var h = H.Create();
        var layer = new RasterLayer(H.Common(1), h.Paint(Canvas, Gradient, wide: true), default);
        var baseline = H.Revision(Canvas, true, layer);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        var drawn = h.Composite(preview, 1, new TileIndex(0, 0));

        Assert.True(H.MaxDelta16(drawn, H.Derive(baseline, 1, new TileIndex(0, 0))) <= 2 * 257);
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public void AnUntouchedLayerIsBuiltOncePerGesture()
    {
        var h = H.Create();
        var baseline = H.Revision(
            Canvas,
            false,
            new RasterLayer(H.Common(1), h.Paint(Canvas, Gradient), default)
        );
        var cache = new LevelTileCache(h.Store);
        var first = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        h.Composite(first, 1, new TileIndex(0, 0));
        int built = cache.BuildCount;
        var second = H.WithPreview(baseline, H.Untouched(Canvas, cache));
        cache.Release();

        h.Composite(second, 1, new TileIndex(0, 0));

        Assert.True(built > 0);
        Assert.Equal(built, cache.BuildCount);
        first.Release();
        second.Release();
        baseline.Release();
    }

    [Fact]
    public void OnlyTilesThatTouchTheRegionAreDrawnDirectly()
    {
        var h = H.Create();
        var baseline = H.Revision(
            Canvas,
            false,
            new RasterLayer(H.Common(1), h.Paint(Canvas, Gradient), default)
        );
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Darkraise.Imaging.Transforms.TransformPreview.ForLayers(
                Canvas,
                System.Collections.Immutable.ImmutableHashSet<LayerId>.Empty,
                new RectD(0, 0, 100, 100),
                0,
                Darkraise.Imaging.Transforms.PreviewMap.Affine(Matrix3x2D.Identity),
                cache
            )
        );
        cache.Release();
        ICompositeProvider provider = new LayerTreeCompositeProvider();
        var dst = new byte[preview.Format.BytesPerTile];

        Assert.True(provider.TryRenderLevelTile(preview, 1, new TileIndex(0, 0), dst));
        Assert.False(provider.TryRenderLevelTile(preview, 1, new TileIndex(1, 1), dst));
        Assert.False(provider.TryRenderLevelTile(baseline, 1, new TileIndex(0, 0), dst));
        preview.Release();
        baseline.Release();
    }

    private static TileSurface AlphaOnly(H h, SizeI size, Func<int, int, byte> value)
    {
        const int T = TileFormat.TileSize;
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, h.Store);
        using var writer = new SurfaceWriter(surface, h.Store);
        var (tx, ty) = TileMath.TileCount(size);
        for (int j = 0; j < ty; j++)
        for (int i = 0; i < tx; i++)
        {
            var span = writer.GetTileSpan(new TileIndex(i, j));
            span.Clear();
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
                if ((i * T) + x < size.Width && (j * T) + y < size.Height)
                    span[(y * T) + x] = value((i * T) + x, (j * T) + y);
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return done;
    }
}
