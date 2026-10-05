using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using H = Darkraise.Imaging.Tests.Compositing.PreviewCompositeHarness;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class PreviewMappedTests
{
    private const int T = TileFormat.TileSize;
    private static readonly SizeI Canvas = new(1024, 1024);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RasterLayer White(H h) =>
        new(
            H.Common(1),
            TileSurface.CreateUniform(Canvas, TileFormat.Bgra8, 0xFFFF_FFFFul, h.Store),
            default
        );

    private static TransformPreview Mapped(
        LayerId target,
        RectD source,
        PreviewMap map,
        LevelTileCache cache
    ) => TransformPreview.ForLayers(Canvas, ImmutableHashSet.Create(target), source, 0, map, cache);

    // True when a level-k pixel lies at least `band` level pixels from every seam of the moved layer:
    // its own edges and its quadrant boundaries, measured in layer space through the inverse map.
    private static Func<int, int, bool> AwayFromSeams(
        PreviewMap map,
        int level,
        PointI offset,
        int size,
        int band
    )
    {
        int step = 1 << level;
        double margin = band * step;
        return (x, y) =>
        {
            var doc = new PointD(((x + 0.5) * step), ((y + 0.5) * step));
            if (!map.TryInverse(doc, out var src))
                return false;
            double lx = src.X - offset.X,
                ly = src.Y - offset.Y;
            bool Near(double v, double line) => Math.Abs(v - line) < margin;
            return !(
                Near(lx, 0)
                || Near(lx, size / 2.0)
                || Near(lx, size)
                || Near(ly, 0)
                || Near(ly, size / 2.0)
                || Near(ly, size)
            );
        };
    }

    [Fact]
    public void AnIdentityMapIsByteIdenticalAtLevelZero()
    {
        var h = H.Create();
        var mask = new LayerMask(
            MaskSurface.CreateUniform(new SizeI(300, 300), 180),
            255,
            new PointI(20, 30),
            true,
            true
        );
        var target = new RasterLayer(
            H.Common(2, BlendMode.Multiply, 0.7f, mask),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(100, 60)
        );
        var baseline = H.Revision(Canvas, false, White(h), target);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(
                target.Id,
                new RectD(100, 60, 512, 512),
                PreviewMap.Affine(Matrix3x2D.Identity),
                cache
            )
        );
        cache.Release();

        for (int ty = 0; ty < 3; ty++)
        for (int tx = 0; tx < 3; tx++)
            Assert.Equal(
                H.Derive(baseline, 0, new TileIndex(tx, ty)),
                h.Composite(preview, 0, new TileIndex(tx, ty))
            );
        preview.Release();
        baseline.Release();
    }

    public static TheoryData<string> Maps =>
        ["translate", "rotate", "scale", "skew", "perspective"];

    private static PreviewMap MapFor(string name)
    {
        var centre = new PointD(512, 512);
        return name switch
        {
            "translate" => PreviewMap.Affine(Matrix3x2D.Translation(96, -40)),
            "rotate" => PreviewMap.Affine(Matrix3x2D.Rotation(0.35, centre)),
            "scale" => PreviewMap.Affine(Matrix3x2D.Scale(0.6, 1.3, centre)),
            "skew" => PreviewMap.Affine(
                Matrix3x2D.Translation(512, 512)
                    * new Matrix3x2D(1, 0.3, 0, 1, 0, 0)
                    * Matrix3x2D.Translation(-512, -512)
            ),
            _ => PreviewMap.Perspective(H.Keystone()),
        };
    }

    private static DocumentCommand CommitFor(LayerId target, string name) =>
        name == "perspective"
            ? new LayerHomographyTransformCommand(
                ImmutableArray.Create(target),
                H.Keystone(),
                ResampleFilter.Bicubic
            )
            : new LayerTransformCommand(
                ImmutableArray.Create(target),
                MapFor(name).AffineForward,
                ResampleFilter.Bicubic
            );

    [Theory]
    [MemberData(nameof(Maps))]
    public async Task TheDraftStaysCloseToTheCommit(string name)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(256, 256)
        );
        var baseline = H.Revision(Canvas, false, White(h), target);
        var map = MapFor(name);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(target.Id, new RectD(256, 256, 512, 512), map, cache)
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        var result = await doc.ExecuteAsync(CommitFor(target.Id, name), ct: Ct);
        Assert.True(result.Succeeded);
        var committed = doc.CurrentRevision;

        for (int ty = 0; ty < 2; ty++)
        for (int tx = 0; tx < 2; tx++)
        {
            var tile = new TileIndex(tx, ty);
            var keep = AwayFromSeams(map, 1, new PointI(256, 256), 512, band: 3);
            bool Keep(int x, int y) => keep((tx * T) + x, (ty * T) + y);
            Assert.True(
                H.MaxDelta(h.Composite(preview, 1, tile), H.Derive(committed, 1, tile), Keep) <= 3,
                $"{name} tile {tx},{ty}"
            );
        }
        preview.Release();
        await doc.CloseAsync();
    }

    // Flat quadrants read the same whichever pixel is picked, so only a pattern that changes steeply from one
    // pixel to the next tells a filtered read from a picked one: here about 15 levels per pixel on each axis.
    private static (byte, byte, byte, byte) Ripples(int x, int y)
    {
        double w = 2 * Math.PI / 24;
        byte v = (byte)Math.Round(128 + (60 * Math.Sin(w * x)) + (60 * Math.Sin(w * y)));
        byte u = (byte)Math.Round(128 + (60 * Math.Cos(w * x)) - (60 * Math.Sin(w * y)));
        return (v, u, (byte)(255 - v), 255);
    }

    [Theory]
    [MemberData(nameof(Maps))]
    public async Task ASteepPatternIsFilteredLikeTheCommit(string name)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(512, 512), Ripples),
            new PointI(256, 256)
        );
        var baseline = H.Revision(Canvas, false, White(h), target);
        var map = MapFor(name);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(target.Id, new RectD(256, 256, 512, 512), map, cache)
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True((await doc.ExecuteAsync(CommitFor(target.Id, name), ct: Ct)).Succeeded);

        var keep = AwayFromSeams(map, 0, new PointI(256, 256), 512, band: 3);
        foreach (
            var tile in new[]
            {
                new TileIndex(1, 1),
                new TileIndex(2, 1),
                new TileIndex(1, 2),
                new TileIndex(2, 2),
            }
        )
        {
            bool Keep(int x, int y) => keep((tile.X * T) + x, (tile.Y * T) + y);
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, tile),
                    H.Derive(doc.CurrentRevision, 0, tile),
                    Keep
                ) <= 3,
                $"{name} tile {tile.X},{tile.Y}"
            );
        }
        preview.Release();
        await doc.CloseAsync();
    }

    [Fact]
    public void ALinkedMaskMovesAndAnUnlinkedOneStays()
    {
        var h = H.Create();
        var shift = PreviewMap.Affine(Matrix3x2D.Translation(128, 0));
        // Both masks hide the left half of the layer's own area.
        LayerMask HalfHidden(bool linked)
        {
            var painted = h.Paint(
                new SizeI(512, 512),
                (x, _) => ((byte)0, (byte)0, (byte)0, (byte)(x < 256 ? 0 : 255))
            );
            return new LayerMask(
                MaskSurface.FromSurface(AlphaFrom(h, painted)),
                255,
                new PointI(0, 0),
                true,
                linked
            );
        }

        foreach (bool linked in new[] { true, false })
        {
            var target = new RasterLayer(
                H.Common(2, mask: HalfHidden(linked)),
                h.Paint(new SizeI(512, 512), H.Quadrants),
                default
            );
            var baseline = H.Revision(Canvas, false, White(h), target);
            var cache = new LevelTileCache(h.Store);
            var preview = H.WithPreview(
                baseline,
                Mapped(target.Id, new RectD(0, 0, 512, 512), shift, cache)
            );
            cache.Release();

            var drawn = h.Composite(preview, 0, new TileIndex(1, 0));
            // Canvas x = 300 is layer x = 172 after the move: hidden if the mask moved with the layer (it
            // sits in the moved mask's hidden half), shown if it stayed (canvas x 300 is the unmoved mask's
            // revealed half).
            int o = ((10 * T) + (300 - T)) * 4;
            bool white = drawn[o] == 255 && drawn[o + 1] == 255 && drawn[o + 2] == 255;
            Assert.Equal(linked, white);
            preview.Release();
            baseline.Release();
        }
    }

    [Fact]
    public async Task APassThroughGroupWithAMultiplyChildMatchesItsCommit()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var child = new RasterLayer(
            H.Common(3, BlendMode.Multiply),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(128, 128)
        );
        var group = new GroupLayer(
            H.Common(2, BlendMode.PassThrough),
            ImmutableArray.Create<LayerNode>(child)
        );
        var baseline = H.Revision(
            Canvas,
            false,
            new RasterLayer(
                H.Common(1),
                h.Paint(Canvas, (x, y) => ((byte)(x / 4), 200, (byte)(y / 4), 255)),
                default
            ),
            group
        );
        var map = PreviewMap.Affine(Matrix3x2D.Translation(64, 32));
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            TransformPreview.ForLayers(
                Canvas,
                ImmutableHashSet.Create(group.Id, child.Id),
                new RectD(128, 128, 512, 512),
                0,
                map,
                cache
            )
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new LayerTransformCommand(
                        ImmutableArray.Create(group.Id),
                        map.AffineForward,
                        ResampleFilter.Bicubic
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        var keep = AwayFromSeams(map, 0, new PointI(128, 128), 512, band: 2);
        Assert.True(
            H.MaxDelta(
                h.Composite(preview, 0, new TileIndex(1, 1)),
                H.Derive(doc.CurrentRevision, 0, new TileIndex(1, 1)),
                (x, y) => keep(T + x, T + y)
            ) <= 2
        );
        preview.Release();
        await doc.CloseAsync();
    }

    [Fact]
    public async Task AnIsolatedGroupTargetMatchesItsCommit()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var child = new RasterLayer(
            H.Common(3, BlendMode.Screen),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(128, 128)
        );
        var group = new GroupLayer(
            H.Common(2, BlendMode.Normal, 0.8f),
            ImmutableArray.Create<LayerNode>(child)
        );
        var baseline = H.Revision(Canvas, false, White(h), group);
        var map = PreviewMap.Affine(Matrix3x2D.Translation(64, 32));
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            TransformPreview.ForLayers(
                Canvas,
                ImmutableHashSet.Create(group.Id, child.Id),
                new RectD(128, 128, 512, 512),
                0,
                map,
                cache
            )
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new LayerTransformCommand(
                        ImmutableArray.Create(group.Id),
                        map.AffineForward,
                        ResampleFilter.Bicubic
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        for (int ty = 0; ty < 3; ty++)
        for (int tx = 0; tx < 3; tx++)
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, new TileIndex(tx, ty)),
                    H.Derive(doc.CurrentRevision, 0, new TileIndex(tx, ty))
                ) <= 1,
                $"tile {tx},{ty}"
            );
        preview.Release();
        await doc.CloseAsync();
    }

    [Fact]
    public void AnUntouchedLayersShadowDrawsAtTheLevel()
    {
        var h = H.Create();
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 255),
            1f,
            DistancePx: 30,
            AngleDeg: 45,
            SizePx: 12,
            SpreadPct: 0f,
            BlendMode.Normal,
            Enabled: true
        );
        var neighbour = new RasterLayer(
            H.Common(3, effects: new LayerEffectStack(ImmutableArray.Create<LayerEffect>(shadow))),
            TileSurface.CreateUniform(new SizeI(200, 200), TileFormat.Bgra8, 0xFF00FF00ul, h.Store),
            new PointI(600, 200)
        );
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(256, 256), H.Quadrants),
            default
        );
        var baseline = H.Revision(Canvas, false, White(h), target, neighbour);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(
                target.Id,
                new RectD(0, 0, Canvas.Width, Canvas.Height),
                PreviewMap.Affine(Matrix3x2D.Identity),
                cache
            )
        );
        cache.Release();

        // The shadow is blurred at half scale rather than downsampled, so it is only close. Its offset also
        // rounds to whole pixels at the render scale: 30 px at 45 degrees lands 21 document px away at
        // level 0 but 11 level px, 22 document px, at level 1, which shifts the penumbra by one pixel. A
        // shadow that vanished, or drew at full-scale offsets on a half-scale canvas, is far outside this.
        Assert.True(
            H.MaxDelta(
                h.Composite(preview, 1, new TileIndex(1, 0)),
                H.Derive(baseline, 1, new TileIndex(1, 0))
            ) <= 24
        );
        preview.Release();
        baseline.Release();
    }

    [Fact]
    public async Task ADropShadowTravelsWithItsLayer()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 255),
            1f,
            DistancePx: 30,
            AngleDeg: 45,
            SizePx: 12,
            SpreadPct: 0f,
            BlendMode.Normal,
            Enabled: true
        );
        var target = new RasterLayer(
            H.Common(2, effects: new LayerEffectStack(ImmutableArray.Create<LayerEffect>(shadow))),
            TileSurface.CreateUniform(new SizeI(200, 200), TileFormat.Bgra8, 0xFF0000FFul, h.Store),
            new PointI(200, 200)
        );
        var baseline = H.Revision(Canvas, false, White(h), target);
        var map = PreviewMap.Affine(Matrix3x2D.Translation(128, 0));
        int outset = LayerEffectRenderer.MeasureOutset(target.Effects, 1.0);
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            TransformPreview.ForLayers(
                Canvas,
                ImmutableHashSet.Create(target.Id),
                new RectD(200, 200, 200, 200),
                outset,
                map,
                cache
            )
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new LayerTransformCommand(
                        ImmutableArray.Create(target.Id),
                        map.AffineForward,
                        ResampleFilter.Bicubic
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        // A whole-pixel move keeps every read exact at level 0, where the effect renders at full scale from
        // the moved alpha exactly as the commit's does.
        foreach (
            var tile in new[]
            {
                new TileIndex(1, 0),
                new TileIndex(1, 1),
                new TileIndex(2, 0),
                new TileIndex(2, 1),
            }
        )
            Assert.True(
                H.MaxDelta(h.Composite(preview, 0, tile), H.Derive(doc.CurrentRevision, 0, tile))
                    <= 1,
                $"level 0 {tile}"
            );
        // At level 1 the shadow is blurred at half scale rather than downsampled, and its offset rounds to
        // whole pixels at that scale (22 document px here against 21 at level 0), so it is only close.
        Assert.True(
            H.MaxDelta(
                h.Composite(preview, 1, new TileIndex(0, 0)),
                H.Derive(doc.CurrentRevision, 1, new TileIndex(0, 0))
            ) <= 24
        );
        preview.Release();
        await doc.CloseAsync();
    }

    [Fact]
    public async Task AnAdjustmentAboveTheTargetStillApplies()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            default
        );
        var invert = new AdjustmentLayer(
            H.Common(3),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var baseline = H.Revision(Canvas, false, White(h), target, invert);
        var map = PreviewMap.Affine(Matrix3x2D.Translation(64, 32));
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(target.Id, new RectD(0, 0, 512, 512), map, cache)
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new LayerTransformCommand(
                        ImmutableArray.Create(target.Id),
                        map.AffineForward,
                        ResampleFilter.Bicubic
                    ),
                    ct: Ct
                )
            ).Succeeded
        );

        for (int ty = 0; ty < 3; ty++)
        for (int tx = 0; tx < 3; tx++)
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, new TileIndex(tx, ty)),
                    H.Derive(doc.CurrentRevision, 0, new TileIndex(tx, ty))
                ) <= 1,
                $"tile {tx},{ty}"
            );
        preview.Release();
        await doc.CloseAsync();
    }

    // A shape moves by composing the map into its own content, which the commit does too, so the draft
    // rasterizes the very content the commit will hold. With a shadow, the effect's cover and the content
    // drawn inside the effect unit both read that content.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMappedShapeDrawsItsCommittedContent(bool withShadow)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 255),
            1f,
            DistancePx: 20,
            AngleDeg: 45,
            SizePx: 8,
            SpreadPct: 0f,
            BlendMode.Normal,
            Enabled: true
        );
        var effects = withShadow
            ? new LayerEffectStack(ImmutableArray.Create<LayerEffect>(shadow))
            : null;
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(100, 100, 200, 200), 0),
            new SolidPaint(new ColorRgba(0, 0, 255, 255)),
            null,
            Matrix3x2D.Identity
        );
        var shape = new ShapeLayer(H.Common(2, effects: effects), content);
        var baseline = H.Revision(Canvas, false, White(h), shape);
        var map = MapFor("rotate");
        var cache = new LevelTileCache(h.Store);
        var preview = H.WithPreview(
            baseline,
            Mapped(shape.Id, new RectD(100, 100, 200, 200), map, cache)
        );
        cache.Release();
        var doc = new Document(engine, DocumentId.New(), baseline);
        Assert.True((await doc.ExecuteAsync(CommitFor(shape.Id, "rotate"), ct: Ct)).Succeeded);

        for (int ty = 0; ty < 2; ty++)
        for (int tx = 0; tx < 2; tx++)
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, new TileIndex(tx, ty)),
                    H.Derive(doc.CurrentRevision, 0, new TileIndex(tx, ty))
                ) <= 1,
                $"tile {tx},{ty}"
            );
        preview.Release();
        await doc.CloseAsync();
    }

    [Fact]
    public void APreviewReachingPastTheCanvasEdgeRendersAndClamps()
    {
        var h = H.Create();
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(512, 512)
        );
        var baseline = H.Revision(Canvas, false, White(h), target);
        var map = PreviewMap.Affine(Matrix3x2D.Translation(400, 400));
        var cache = new LevelTileCache(h.Store);
        var raw = Mapped(target.Id, new RectD(512, 512, 512, 512), map, cache);
        Assert.Equal(new RectI(512, 512, 512, 512), raw.Region);
        var preview = H.WithPreview(baseline, raw);
        cache.Release();

        var drawn = h.Composite(preview, 1, new TileIndex(1, 1));

        // Level-1 tile (1,1) covers document 512..1024. Document (600, 600) is where the layer WAS: now white.
        // Document (950, 950) is 38 px into the moved layer's top-left quadrant: red. Nothing past 1024 exists.
        int Pixel(int docX, int docY) => ((((docY / 2) - T) * T) + ((docX / 2) - T)) * 4;
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, drawn.AsSpan(Pixel(600, 600), 4).ToArray());
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, drawn.AsSpan(Pixel(950, 950), 4).ToArray());
        preview.Release();
        baseline.Release();
    }

    private static TileSurface AlphaFrom(H h, TileSurface bgra)
    {
        var size = bgra.Size;
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, h.Store);
        using var writer = new SurfaceWriter(surface, h.Store);
        var (tx, ty) = TileMath.TileCount(size);
        for (int j = 0; j < ty; j++)
        for (int i = 0; i < tx; i++)
        {
            using var src = bgra.ReadTile(new TileIndex(i, j));
            var span = writer.GetTileSpan(new TileIndex(i, j));
            for (int p = 0; p < T * T; p++)
                span[p] = src.Pixels[(p * 4) + 3];
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return done;
    }
}
