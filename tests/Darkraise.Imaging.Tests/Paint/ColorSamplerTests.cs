using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

public sealed class ColorSamplerTests
{
    private static readonly LayerId BackgroundId = new(1);

    private static RasterLayer MakeRasterLayer(LayerId id, TileSurface surface, PointI offset) =>
        new(
            new LayerCommon(
                id,
                "Layer",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            surface,
            offset
        );

    private static DocumentRevision RevisionWithLayers(
        SizeI canvas,
        ColorDepth depth,
        params RasterLayer[] layers
    )
    {
        var builder = ImmutableArray.CreateBuilder<LayerNode>(layers.Length);
        foreach (var layer in layers)
            builder.Add(layer);
        var root = GroupLayer.NewRoot(canvas).WithChildren(builder.ToImmutable());
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72.0,
            depth,
            ColorProfileId.SRgb,
            root
        );
    }

    private static CompositeSampler NewCompositeSampler(TileStore store) =>
        new(new Compositor(new LayerTreeCompositeProvider(), store));

    private static ulong PackBgra8(ColorRgba c) =>
        (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    private static TileSurface UniformSurface(
        TileStore store,
        SizeI size,
        TileFormat format,
        ColorRgba color
    ) => TileSurface.CreateUniform(size, format, PackBgra8(color), store);

    // Alternating black/white pixels, opaque, over the whole physical tile — GetTileSpan always
    // returns the full 256x256 buffer regardless of the logical canvas size.
    private static void FillCheckerboard8(Span<byte> tile)
    {
        const int t = TileFormat.TileSize;
        for (int y = 0; y < t; y++)
        for (int x = 0; x < t; x++)
        {
            int o = (y * t + x) * 4;
            byte v = (x + y) % 2 == 0 ? (byte)0 : (byte)255;
            tile[o] = v;
            tile[o + 1] = v;
            tile[o + 2] = v;
            tile[o + 3] = 255;
        }
    }

    private static TileSurface PaintedSurface(
        TileStore store,
        SizeI size,
        TileFormat format,
        Action<Span<byte>> paint
    )
    {
        var blank = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(blank, store);
        paint(writer.GetTileSpan(new TileIndex(0, 0)));
        var painted = writer.Complete(out var delta);
        delta.Dispose(); // test-only: no adopting revision handoff needed (mirrors DocumentRevisionTests)
        return painted;
    }

    private static void FillTileSolidColor8(Span<byte> tile, ColorRgba c)
    {
        const int t = TileFormat.TileSize;
        for (int y = 0; y < t; y++)
        for (int x = 0; x < t; x++)
        {
            int o = (y * t + x) * 4;
            tile[o] = c.B;
            tile[o + 1] = c.G;
            tile[o + 2] = c.R;
            tile[o + 3] = c.A;
        }
    }

    // Fills the two horizontally-adjacent tiles (0,0) and (1,0) with distinct solid colors,
    // leaving every other tile at the default blank (transparent-black) value. Used to prove
    // SampleActiveLayer's per-tile inner-offset math (ColorSampler.cs:131) attributes each
    // pixel in a window to the correct tile when the window straddles the tile boundary.
    private static TileSurface PaintedTwoColumnSurface(
        TileStore store,
        SizeI size,
        TileFormat format,
        ColorRgba leftColor,
        ColorRgba rightColor
    )
    {
        var blank = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(blank, store);
        FillTileSolidColor8(writer.GetTileSpan(new TileIndex(0, 0)), leftColor);
        FillTileSolidColor8(writer.GetTileSpan(new TileIndex(1, 0)), rightColor);
        var painted = writer.Complete(out var delta);
        delta.Dispose();
        return painted;
    }

    private static void WritePixel16(
        Span<byte> tile,
        int x,
        int y,
        ushort b,
        ushort g,
        ushort r,
        ushort a
    )
    {
        const int t = TileFormat.TileSize;
        var channels = MemoryMarshal.Cast<byte, ushort>(tile.Slice((y * t + x) * 8, 8));
        channels[0] = b;
        channels[1] = g;
        channels[2] = r;
        channels[3] = a;
    }

    // A uniform Bgra16 background with exactly one pixel overridden to a different color --
    // used to build a heterogeneous 16-bit averaging window with a precise, known pixel mix.
    private static TileSurface UniformSurfaceWithOnePixel16(
        TileStore store,
        SizeI size,
        ulong backgroundPacked,
        int px,
        int py,
        ushort b,
        ushort g,
        ushort r,
        ushort a
    )
    {
        var blank = TileSurface.CreateUniform(size, TileFormat.Bgra16, backgroundPacked, store);
        using var writer = new SurfaceWriter(blank, store);
        WritePixel16(writer.GetTileSpan(new TileIndex(0, 0)), px, py, b, g, r, a);
        var painted = writer.Complete(out var delta);
        delta.Dispose();
        return painted;
    }

    [Fact]
    public void Sample_Point_And_Average_ActiveVsComposite()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(64, 64);
        var surface = PaintedSurface(store, canvas, TileFormat.Bgra8, FillCheckerboard8);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        var pt = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(1.5, 1.5),
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            BackgroundId
        );
        var avg = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(1.5, 1.5),
            SampleScope.ActiveLayer,
            SampleAverage.Average3x3,
            BackgroundId
        );
        Assert.NotEqual(pt, avg); // averaging blends the checker
        Assert.Null(
            ColorSampler.Sample(
                rev,
                composite.TakeStamp(),
                composite,
                new PointD(-5, -5),
                SampleScope.ActiveLayer,
                SampleAverage.Point,
                BackgroundId
            )
        );
    }

    [Fact]
    public void Sample_SixteenBitSurface_ConvertsToEightBitRgba()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(16, 16);
        const ushort b16 = 0x2345;
        const ushort g16 = 0x789A;
        const ushort r16 = 0xBCDE;
        const ushort a16 = 0xFFFF;
        ulong packed = b16 | ((ulong)g16 << 16) | ((ulong)r16 << 32) | ((ulong)a16 << 48);

        var surface = TileSurface.CreateUniform(canvas, TileFormat.Bgra16, packed, store);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc16, layer);
        var composite = NewCompositeSampler(store);

        var color = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(3.5, 3.5),
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            BackgroundId
        );

        Assert.Equal(
            new ColorRgba(
                DepthMath.Reduce16To8(r16),
                DepthMath.Reduce16To8(g16),
                DepthMath.Reduce16To8(b16),
                DepthMath.Reduce16To8(a16)
            ),
            color
        );
    }

    [Fact]
    public void Sample_Average3x3AtCorner_ClampsToExistingTwoByTwo()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(8, 8);
        var surface = PaintedSurface(store, canvas, TileFormat.Bgra8, FillCheckerboard8);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        var avg = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(0.0, 0.0),
            SampleScope.ActiveLayer,
            SampleAverage.Average3x3,
            BackgroundId
        );

        // The 3x3 window around (0,0) is (-1,-1,3,3); only the (0,0)-(1,1) 2x2 block exists inside the
        // canvas. That block is 2 black (0) + 2 white (255) pixels, alpha 255 throughout: R=G=B=128, A=255.
        Assert.Equal(new ColorRgba(128, 128, 128, 255), avg);
    }

    [Fact]
    public void Sample_ActiveLayer_HonorsNonZeroOffset()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(16, 16);
        var surfaceSize = new SizeI(4, 4);
        var offset = new PointI(2, 3);
        var distinct = new ColorRgba(10, 20, 30, 255);

        var surface = UniformSurface(store, surfaceSize, TileFormat.Bgra8, distinct);
        var layer = MakeRasterLayer(BackgroundId, surface, offset);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        // Document (2.5, 3.5) -> pixel (2,3) -> local (0,0): inside the offset layer's surface.
        var atOffset = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(2.5, 3.5),
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            BackgroundId
        );
        Assert.Equal(distinct, atOffset);

        // Document (0.5, 0.5) -> pixel (0,0) -> local (-2,-3): outside the surface once Offset is
        // correctly subtracted. Ignoring the offset would wrongly land on local (0,0) and return
        // the same distinct color instead of null.
        var beforeOffset = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(0.5, 0.5),
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            BackgroundId
        );
        Assert.Null(beforeOffset);
    }

    [Fact]
    public void Sample_CompositeVsActiveLayer_DifferWhenOverlaid()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(16, 16);
        var bottomColor = new ColorRgba(200, 0, 0, 255);
        var topColor = new ColorRgba(0, 200, 0, 255);
        var bottomId = new LayerId(1);
        var topId = new LayerId(2);

        var bottom = MakeRasterLayer(
            bottomId,
            UniformSurface(store, canvas, TileFormat.Bgra8, bottomColor),
            default
        );
        var top = MakeRasterLayer(
            topId,
            UniformSurface(store, canvas, TileFormat.Bgra8, topColor),
            default
        );
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, bottom, top); // bottom -> top order
        var composite = NewCompositeSampler(store);
        var point = new PointD(4.5, 4.5);

        var activeColor = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            point,
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            bottomId
        );
        var compositeColor = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            point,
            SampleScope.Composite,
            SampleAverage.Point
        );

        Assert.Equal(bottomColor, activeColor);
        Assert.Equal(topColor, compositeColor); // opaque Normal top fully occludes the bottom
        Assert.NotEqual(activeColor, compositeColor);
    }

    [Fact]
    public void Sample_ActiveLayerScope_NullActiveLayerId_Throws()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(8, 8);
        var layer = MakeRasterLayer(
            BackgroundId,
            UniformSurface(store, canvas, TileFormat.Bgra8, new ColorRgba(1, 2, 3, 255)),
            default
        );
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        Assert.Throws<ArgumentException>(() =>
            ColorSampler.Sample(
                rev,
                composite.TakeStamp(),
                composite,
                new PointD(1, 1),
                SampleScope.ActiveLayer,
                SampleAverage.Point
            )
        );
    }

    [Fact]
    public void Sample_ActiveLayerScope_NonRasterLayer_ReturnsNull()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(8, 8);
        var layer = MakeRasterLayer(
            BackgroundId,
            UniformSurface(store, canvas, TileFormat.Bgra8, new ColorRgba(1, 2, 3, 255)),
            default
        );
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        Assert.Null(
            ColorSampler.Sample(
                rev,
                composite.TakeStamp(),
                composite,
                new PointD(1, 1),
                SampleScope.ActiveLayer,
                SampleAverage.Point,
                LayerId.Root // the root GroupLayer, not a RasterLayer
            )
        );
    }

    [Fact]
    public void Sample_ActiveLayer_WindowStraddlesTileBoundary_AveragesAcrossBothTiles()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(512, 300); // 2 tile columns x 2 tile rows of 256px tiles
        var leftColor = new ColorRgba(50, 60, 70, 255);
        var rightColor = new ColorRgba(200, 180, 160, 255);
        var surface = PaintedTwoColumnSurface(
            store,
            canvas,
            TileFormat.Bgra8,
            leftColor,
            rightColor
        );
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        // 3x3 window centered at (256,100): column 255 is the last column of tile (0,0);
        // columns 256-257 are the first two columns of tile (1,0). A per-pixel tile
        // misattribution bug in SampleActiveLayer's TilesCovering/inner-offset math would read
        // the wrong color for some pixels and change this average: 3 leftColor + 6 rightColor
        // pixels -> R=150, G=140, B=130, A=255.
        var color = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(256.5, 100.5),
            SampleScope.ActiveLayer,
            SampleAverage.Average3x3,
            BackgroundId
        );

        Assert.Equal(new ColorRgba(150, 140, 130, 255), color);
    }

    [Fact]
    public void Sample_CompositeScope_SixteenBitSurface_ConvertsToEightBitRgba()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(16, 16);
        const ushort b16 = 0x2345;
        const ushort g16 = 0x789A;
        const ushort r16 = 0xBCDE;
        const ushort a16 = 0xFFFF;
        ulong packed = b16 | ((ulong)g16 << 16) | ((ulong)r16 << 32) | ((ulong)a16 << 48);

        var surface = TileSurface.CreateUniform(canvas, TileFormat.Bgra16, packed, store);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc16, layer);
        var composite = NewCompositeSampler(store);

        // Same surface as Sample_SixteenBitSurface_ConvertsToEightBitRgba, but through
        // SampleComposite (composite.ReadCompositeRegion) instead of SampleActiveLayer. A
        // single opaque, full-opacity, Normal-blend layer composites through unchanged over a
        // transparent backdrop, so the expected 8-bit result is identical -- this exercises the
        // composite lease's independently computed bpp/stride path, not the active-layer
        // tile-read path the other test already covers.
        var color = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(3.5, 3.5),
            SampleScope.Composite,
            SampleAverage.Point
        );

        Assert.Equal(
            new ColorRgba(
                DepthMath.Reduce16To8(r16),
                DepthMath.Reduce16To8(g16),
                DepthMath.Reduce16To8(b16),
                DepthMath.Reduce16To8(a16)
            ),
            color
        );
    }

    [Fact]
    public void Sample_SixteenBitAverage_ReducesEachPixelThenAveragesTheEightBitValues()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(16, 16);

        // Background fills 8 of the window's 9 pixels; one pixel (2,2) -- the window's
        // top-left corner -- is overridden to a distinct color. Values are chosen so
        // DepthMath.Reduce16To8 applied per pixel then averaged (the implemented order, in
        // Accumulate/ToColor) disagrees with averaging the raw ushort values first and
        // reducing once: B is 20 vs 19, G is 36 vs 35, R is 51 vs 50 between the two orders.
        // Alpha is uniform (both 0xFFFF) so it cannot discriminate and is included only to
        // keep every pixel fully opaque.
        const ushort bgB = 0x1400,
            bgG = 0x2400,
            bgR = 0x3300,
            bgA = 0xFFFF;
        const ushort oddB = 0x1000,
            oddG = 0x2000,
            oddR = 0x3000,
            oddA = 0xFFFF;
        ulong bgPacked = bgB | ((ulong)bgG << 16) | ((ulong)bgR << 32) | ((ulong)bgA << 48);

        var surface = UniformSurfaceWithOnePixel16(
            store,
            canvas,
            bgPacked,
            2,
            2,
            oddB,
            oddG,
            oddR,
            oddA
        );
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc16, layer);
        var composite = NewCompositeSampler(store);

        var color = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(3.5, 3.5),
            SampleScope.ActiveLayer,
            SampleAverage.Average3x3,
            BackgroundId
        );

        Assert.Equal(new ColorRgba(51, 36, 20, 255), color);
    }

    [Fact]
    public void Sample_NegativeFractionalPoint_FloorsRatherThanTruncatesTowardZero()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(8, 8);
        var surface = PaintedSurface(store, canvas, TileFormat.Bgra8, FillCheckerboard8);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        // Math.Floor(-0.5) = -1 (column -1 is outside the canvas -> null). Truncating toward
        // zero instead would give (int)(-0.5) = 0, wrongly landing inside the canvas and
        // returning a real color instead of null.
        var color = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(-0.5, 3),
            SampleScope.ActiveLayer,
            SampleAverage.Point,
            BackgroundId
        );

        Assert.Null(color);
    }

    [Fact]
    public void Sample_Average3x3AtBottomRightCorner_ClampsToExistingTwoByTwo()
    {
        var store = TileStore.CreateForTests(64 * 1024 * 1024);
        var canvas = new SizeI(8, 8);
        var surface = PaintedSurface(store, canvas, TileFormat.Bgra8, FillCheckerboard8);
        var layer = MakeRasterLayer(BackgroundId, surface, default);
        var rev = RevisionWithLayers(canvas, ColorDepth.Bpc8, layer);
        var composite = NewCompositeSampler(store);

        var avg = ColorSampler.Sample(
            rev,
            composite.TakeStamp(),
            composite,
            new PointD(7.5, 7.5),
            SampleScope.ActiveLayer,
            SampleAverage.Average3x3,
            BackgroundId
        );

        // The 3x3 window around (7,7) is (6,6,3,3); only the (6,6)-(7,7) 2x2 block exists
        // inside the canvas -- the opposite corner from Sample_Average3x3AtCorner_ClampsToExistingTwoByTwo.
        // Checkerboard parity gives 2 black (0) + 2 white (255) pixels, alpha 255 throughout:
        // R=G=B=128, A=255.
        Assert.Equal(new ColorRgba(128, 128, 128, 255), avg);
    }
}
