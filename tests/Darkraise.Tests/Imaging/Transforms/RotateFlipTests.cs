using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Goldens;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-04: canvas and per-layer rotate/flip. 90°/180°/mirror are bit-lossless integer permutations
// (NFR-13 losslessness goldens: rotate-90×4 = identity, flip×2 = identity, both depths); arbitrary angle
// resamples every layer and expands the canvas.
public sealed class RotateFlipTests
{
    private static EngineRuntime NewRuntime() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Document DocFromRevision(EngineRuntime rt, DocumentRevision rev0) => new(rt, DocumentId.New(), rev0);

    private static LayerCommon Common(uint id, LayerMask? mask = null) =>
        new(new LayerId(id), $"L{id}", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, mask, LayerEffectStack.Empty, id);

    private static RasterLayer Raster(uint id, TileSurface surface, PointI offset, LayerMask? mask = null) =>
        new(Common(id, mask), surface, offset);

    private static DocumentRevision Rev(SizeI canvas, ColorDepth depth, params LayerNode[] children) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(children))
        );

    private static DocumentRevision RevFull(
        SizeI canvas,
        GroupLayer root,
        DocumentSelection selection,
        ImmutableArray<Guide> guides,
        ImmutableArray<AlphaChannel> channels
    ) =>
        new(
            new RevisionId(0),
            canvas,
            72,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            channels,
            guides,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );

    // Deterministic integer noise (LCG). 16-bit values fill the full 0..65535 range so a byte-pair swap
    // in a 16-bit permutation would corrupt the hash (v*257 8→16 expansion cannot catch it — equal bytes).
    private static PixelBuffer NoiseImage(int w, int h, ColorDepth depth, uint seed)
    {
        bool wide = depth == ColorDepth.Bpc16;
        var buf = PixelBuffer.Allocate(w, h, 4, wide ? BitDepth.Sixteen : BitDepth.Eight);
        uint s = seed;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            for (int c = 0; c < 3; c++)
            {
                s = s * 1664525u + 1013904223u;
                int v = wide ? (int)((s >> 8) & 0xFFFF) : (int)((s >> 16) & 0xFF);
                buf.SetSample(x, y, c, v);
            }
            buf.SetSample(x, y, 3, wide ? 65535 : 255);
        }
        return buf;
    }

    private static TileSurface Noise(EngineRuntime rt, int w, int h, ColorDepth depth, uint seed) =>
        GoldenSurfaces.FromPixelBuffer(NoiseImage(w, h, depth, seed), depth, rt.Store);

    private static TileSurface Uniform(EngineRuntime rt, SizeI size, ColorDepth depth) =>
        TileSurface.CreateUniform(size, DepthMath.ToTileFormat(depth, TileChannels.Bgra), 0ul, rt.Store);

    // Opaque-black BGRA surface with one bright-red pixel at (mx,my) — a locatable marker.
    private static TileSurface MarkedSurface(EngineRuntime rt, int w, int h, int mx, int my)
    {
        var surface = TileSurface.CreateUniform(
            new SizeI(w, h),
            TileFormat.Bgra8,
            0xFF000000ul, // B=0 G=0 R=0 A=255 (little-endian)
            rt.Store
        );
        using var writer = new SurfaceWriter(surface, rt.Store);
        int ts = TileFormat.TileSize;
        var span = writer.GetTileSpan(new TileIndex(mx / ts, my / ts));
        int i = ((my % ts) * ts + (mx % ts)) * 4;
        span[i] = 0; // B
        span[i + 1] = 0; // G
        span[i + 2] = 255; // R
        span[i + 3] = 255; // A
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    private static MaskSurface PaintedFilled(EngineRuntime rt, SizeI size, int x0, int y0, int x1, int y1)
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, rt.Store);
        using var writer = new SurfaceWriter(surface, rt.Store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
            span[y * TileFormat.TileSize + x] = 255;
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(result);
    }

    // ---- raw content hashing (compositor-independent, proves the surface bytes) -------------------

    private static byte[] SurfaceBytes(TileSurface s)
    {
        int w = s.Size.Width,
            h = s.Size.Height,
            bpp = s.Format.BytesPerPixel,
            ts = TileFormat.TileSize;
        var outb = new byte[w * h * bpp];
        var (tilesX, tilesY) = TileMath.TileCount(s.Size);
        Span<byte> uniform = stackalloc byte[8];
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var ti = new TileIndex(tx, ty);
            int baseX = tx * ts,
                baseY = ty * ts;
            int cols = Math.Min(ts, w - baseX),
                rows = Math.Min(ts, h - baseY);
            if (s.TryGetUniform(ti, out ulong v))
            {
                BitConverter.TryWriteBytes(uniform, v);
                for (int py = 0; py < rows; py++)
                for (int px = 0; px < cols; px++)
                {
                    int o = ((baseY + py) * w + baseX + px) * bpp;
                    for (int k = 0; k < bpp; k++)
                        outb[o + k] = uniform[k];
                }
                continue;
            }
            using var lease = s.ReadTile(ti);
            var pixels = lease.Pixels;
            for (int py = 0; py < rows; py++)
            for (int px = 0; px < cols; px++)
            {
                int src = (py * ts + px) * bpp;
                int o = ((baseY + py) * w + baseX + px) * bpp;
                for (int k = 0; k < bpp; k++)
                    outb[o + k] = pixels[src + k];
            }
        }
        return outb;
    }

    private static byte[] HashSurface(TileSurface s) => SHA256.HashData(SurfaceBytes(s));

    private static (int B, int G, int R, int A) ReadBgra8(TileSurface s, int x, int y)
    {
        int ts = TileFormat.TileSize;
        var ti = new TileIndex(x / ts, y / ts);
        int i = ((y % ts) * ts + (x % ts)) * 4;
        if (s.TryGetUniform(ti, out ulong v))
            return ((int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF), (int)((v >> 24) & 0xFF));
        using var lease = s.ReadTile(ti);
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static RasterLayer Layer(Document doc, uint id) => (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;

    // ---- brief step 1: rotate-90×4 = bit-exact identity, both depths ------------------------------

    [Fact]
    public async Task RotateCanvas90_FourTimes_IsBitExactIdentity_BothDepths()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var depth in new[] { ColorDepth.Bpc8, ColorDepth.Bpc16 })
        {
            await using var rt = NewRuntime();
            var doc = DocFromRevision(
                rt,
                Rev(new SizeI(300, 200), depth, Raster(1, Noise(rt, 300, 200, depth, 0xC0FFEEu), new PointI(0, 0)))
            );
            byte[] hash0 = HashSurface(Layer(doc, 1).Surface);

            for (int i = 0; i < 4; i++)
            {
                var r = await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct);
                Assert.True(r.Succeeded);
            }

            Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
            var final = Layer(doc, 1);
            Assert.Equal(new PointI(0, 0), final.Offset);
            Assert.Equal(hash0, HashSurface(final.Surface));
        }
    }

    [Fact]
    public async Task RotateCanvas180_Twice_IsBitExactIdentity_BothDepths()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var depth in new[] { ColorDepth.Bpc8, ColorDepth.Bpc16 })
        {
            await using var rt = NewRuntime();
            var doc = DocFromRevision(
                rt,
                Rev(new SizeI(300, 200), depth, Raster(1, Noise(rt, 300, 200, depth, 7u), new PointI(0, 0)))
            );
            byte[] hash0 = HashSurface(Layer(doc, 1).Surface);

            for (int i = 0; i < 2; i++)
                Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Half), null, ct)).Succeeded);

            Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
            Assert.Equal(hash0, HashSurface(Layer(doc, 1).Surface));
        }
    }

    [Fact]
    public async Task RotateCanvasCcw90_UndoesCw90()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(300, 200), ColorDepth.Bpc8, Raster(1, Noise(rt, 300, 200, ColorDepth.Bpc8, 3u), new PointI(0, 0)))
        );
        byte[] hash0 = HashSurface(Layer(doc, 1).Surface);

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);
        Assert.Equal(new SizeI(200, 300), doc.CurrentRevision.CanvasSize);
        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Ccw90), null, ct)).Succeeded);

        Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
        Assert.Equal(hash0, HashSurface(Layer(doc, 1).Surface));
    }

    [Fact]
    public async Task FlipCanvas_Twice_IsBitExactIdentity_BothAxes()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var axis in new[] { FlipAxis.Horizontal, FlipAxis.Vertical })
        {
            await using var rt = NewRuntime();
            var doc = DocFromRevision(
                rt,
                Rev(new SizeI(300, 200), ColorDepth.Bpc8, Raster(1, Noise(rt, 300, 200, ColorDepth.Bpc8, 42u), new PointI(0, 0)))
            );
            byte[] hash0 = HashSurface(Layer(doc, 1).Surface);

            for (int i = 0; i < 2; i++)
                Assert.True((await doc.ExecuteAsync(new FlipCanvasCommand(axis), null, ct)).Succeeded);

            Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
            Assert.Equal(hash0, HashSurface(Layer(doc, 1).Surface));
        }
    }

    // ---- brief step 1: per-layer flip touches only the target -------------------------------------

    [Fact]
    public async Task FlipLayer_AffectsOnlyTargetLayer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(64, 64),
                ColorDepth.Bpc8,
                Raster(1, Noise(rt, 64, 64, ColorDepth.Bpc8, 1u), new PointI(0, 0)),
                Raster(2, Noise(rt, 64, 64, ColorDepth.Bpc8, 2u), new PointI(0, 0))
            )
        );
        var before1 = Layer(doc, 1);
        var before2 = Layer(doc, 2);

        var r = await doc.ExecuteAsync(
            new FlipLayersCommand(ImmutableArray.Create(new LayerId(1)), FlipAxis.Horizontal),
            null,
            ct
        );
        Assert.True(r.Succeeded);

        // The untouched layer is shared by reference (byte-identical, strongest proof); the target changed.
        Assert.Same(before2, Layer(doc, 2));
        Assert.NotSame(before1, Layer(doc, 1));
        Assert.Equal(new SizeI(64, 64), doc.CurrentRevision.CanvasSize); // canvas untouched
    }

    // ---- non-tile-aligned canvas: a marked pixel lands at the exact mapped position ---------------

    [Fact]
    public async Task RotateCanvas90_NonAligned_MapsMarkedPixelExactly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        const int w = 300,
            h = 200,
            mx = 10,
            my = 20;
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(w, h), ColorDepth.Bpc8, Raster(1, MarkedSurface(rt, w, h, mx, my), new PointI(0, 0)))
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);

        var surface = Layer(doc, 1).Surface;
        Assert.Equal(new SizeI(h, w), surface.Size); // dims swapped
        // Cw90 forward: src(x,y) → dst(H-1-y, x) = (179, 10).
        var (b, g, rr, a) = ReadBgra8(surface, h - 1 - my, mx);
        Assert.Equal((0, 0, 255, 255), (b, g, rr, a));
        // A neighbor is opaque black, confirming the marker did not smear.
        var (nb, ng, nr, na) = ReadBgra8(surface, h - 1 - my - 1, mx);
        Assert.Equal((0, 0, 0, 255), (nb, ng, nr, na));
    }

    // ---- canvas offset remap (including a negative offset) ----------------------------------------

    [Fact]
    public async Task RotateCanvas90_RemapsLayerOffsets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(100, 80),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(10, 20), ColorDepth.Bpc8), new PointI(30, 40)),
                Raster(2, Uniform(rt, new SizeI(10, 20), ColorDepth.Bpc8), new PointI(-5, 40))
            )
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);
        Assert.Equal(new SizeI(80, 100), doc.CurrentRevision.CanvasSize);

        // Cw90: newOffset = (CH - oy - lh, ox); dims swap to (lh, lw).
        var a = Layer(doc, 1);
        Assert.Equal(new SizeI(20, 10), a.Surface.Size);
        Assert.Equal(new PointI(80 - 40 - 20, 30), a.Offset); // (20, 30)
        var b = Layer(doc, 2);
        Assert.Equal(new PointI(80 - 40 - 20, -5), b.Offset); // (20, -5) — negative offset survives
    }

    // ---- selection rotates with the canvas --------------------------------------------------------

    [Fact]
    public async Task RotateCanvas90_RotatesActiveSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        // Left strip x∈[0,40), full height, on a 200×100 canvas.
        var selMask = PaintedFilled(rt, new SizeI(200, 100), 0, 0, 40, 100);
        var selection = new DocumentSelection(SelectionState.FromMask(selMask, 1), null, null);
        ulong versionBefore = selection.Active.Version;
        var root = GroupLayer
            .NewRoot(new SizeI(200, 100))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Uniform(rt, new SizeI(200, 100), ColorDepth.Bpc8), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(200, 100), root, selection, ImmutableArray<Guide>.Empty, ImmutableArray<AlphaChannel>.Empty)
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);

        var active = doc.CurrentRevision.Selection.Active;
        Assert.True(active.IsActive);
        Assert.True(active.Version > versionBefore);
        Assert.Equal(new SizeI(100, 200), active.Mask.Size); // canvas-sized, dims swapped
        // Left strip becomes the top strip: x∈[0,100), y∈[0,40).
        Assert.Equal(new RectI(0, 0, 100, 40), active.Bounds);
    }

    // ---- guides remap (Cw90 axis swap) ------------------------------------------------------------

    [Fact]
    public async Task RotateCanvas90_RemapsGuidesWithAxisSwap()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Vertical, 50), // x = 50
            new Guide(new GuideId(2), GuideOrientation.Horizontal, 30) // y = 30
        );
        var root = GroupLayer
            .NewRoot(new SizeI(200, 100))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Uniform(rt, new SizeI(200, 100), ColorDepth.Bpc8), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(200, 100), root, DocumentSelection.Empty, guides, ImmutableArray<AlphaChannel>.Empty)
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);

        var g = doc.CurrentRevision.Guides;
        // Cw90: vertical(x) → horizontal(x); horizontal(y) → vertical(CH - y).
        var fromVertical = g[0].Id == new GuideId(1) ? g[0] : g[1];
        var fromHorizontal = g[0].Id == new GuideId(2) ? g[0] : g[1];
        Assert.Equal(GuideOrientation.Horizontal, fromVertical.Orientation);
        Assert.Equal(50, fromVertical.Position);
        Assert.Equal(GuideOrientation.Vertical, fromHorizontal.Orientation);
        Assert.Equal(70, fromHorizontal.Position); // 100 - 30
    }

    // ---- canvas op transforms mask + alpha channel (coverage matrix) ------------------------------

    [Fact]
    public async Task RotateCanvas90_TransformsMaskAndAlphaChannel()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var mask = new LayerMask(
            PaintedFilled(rt, new SizeI(10, 20), 0, 0, 10, 20),
            255,
            new PointI(30, 40),
            enabled: true,
            linkedToLayer: true
        );
        var channels = ImmutableArray.Create(
            new AlphaChannel(new ChannelId(1), "spot", PaintedFilled(rt, new SizeI(100, 80), 0, 0, 100, 80))
        );
        var root = GroupLayer
            .NewRoot(new SizeI(100, 80))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    Raster(1, Uniform(rt, new SizeI(10, 20), ColorDepth.Bpc8), new PointI(30, 40), mask)
                )
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(100, 80), root, DocumentSelection.Empty, ImmutableArray<Guide>.Empty, channels)
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);

        var layer = Layer(doc, 1);
        Assert.NotNull(layer.Mask);
        Assert.Equal(new SizeI(20, 10), layer.Mask!.Surface.Size); // mask dims swapped
        Assert.Equal(new PointI(80 - 40 - 20, 30), layer.Mask.Offset); // same Cw90 offset remap
        var ch = doc.CurrentRevision.AlphaChannels[0];
        Assert.Equal(new SizeI(80, 100), ch.Surface.Size); // alpha channel dims swapped with canvas
    }

    // ---- arbitrary angle: expand canvas, reject over-limit, drop guides ---------------------------

    [Fact]
    public async Task RotateCanvasArbitrary_ExpandsCanvasToRotatedBounds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(200, 100), ColorDepth.Bpc8, Raster(1, Noise(rt, 200, 100, ColorDepth.Bpc8, 9u), new PointI(0, 0)))
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, 45), null, ct)).Succeeded);

        var canvas = doc.CurrentRevision.CanvasSize;
        Assert.True(canvas.Width > 200 && canvas.Height > 100, $"expected expansion, got {canvas.Width}×{canvas.Height}");
        var layer = Layer(doc, 1);
        Assert.True(layer.Surface.Size.Width > 200); // the layer surface grew to the rotated bounds
    }

    // The sine of such an angle is not quite 0 or 1.
    [Theory]
    [InlineData(180, 200, 100)]
    [InlineData(-90, 100, 200)]
    [InlineData(270, 100, 200)]
    public async Task RotateCanvasArbitrary_ByAStraightAngle_AddsNoColumnOrRow(double degrees, int width, int height)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(200, 100), ColorDepth.Bpc8, Raster(1, Noise(rt, 200, 100, ColorDepth.Bpc8, 9u), new PointI(0, 0)))
        );

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, degrees), null, ct)).Succeeded);

        Assert.Equal(new SizeI(width, height), doc.CurrentRevision.CanvasSize);
        Assert.Equal(new SizeI(width, height), Layer(doc, 1).Surface.Size);
    }

    [Fact]
    public async Task RotateCanvasArbitrary_OverLimit_FailsTypedBeforeMutating()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        // 15000×10000 rotated 45° → ~17678² ≈ 312 MP, over the 200 MP total-pixel cap.
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(15000, 10000),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(15000, 10000), ColorDepth.Bpc8), new PointI(0, 0))
            )
        );
        var before = doc.CurrentRevision;

        var r = await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, 45), null, ct);
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(DocumentLimitException), r.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision); // document untouched
    }

    [Fact]
    public async Task RotateCanvasArbitrary_DropsGuidesWithWarning()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var guides = ImmutableArray.Create(new Guide(new GuideId(1), GuideOrientation.Vertical, 50));
        var root = GroupLayer
            .NewRoot(new SizeI(200, 100))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, Noise(rt, 200, 100, ColorDepth.Bpc8, 5u), new PointI(0, 0)))
            );
        var doc = DocFromRevision(
            rt,
            RevFull(new SizeI(200, 100), root, DocumentSelection.Empty, guides, ImmutableArray<AlphaChannel>.Empty)
        );

        var r = await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, 30), null, ct);
        Assert.True(r.Succeeded);
        Assert.Empty(doc.CurrentRevision.Guides);
        Assert.Contains(r.Warnings, w => w.Code == "GuidesDroppedOnRotate");
    }

    // ---- per-layer rotate about content center ----------------------------------------------------

    [Fact]
    public async Task RotateLayer90_AboutContentCenter_OtherLayerUntouched()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(200, 200),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(40, 20), ColorDepth.Bpc8), new PointI(30, 50)),
                Raster(2, Noise(rt, 200, 200, ColorDepth.Bpc8, 11u), new PointI(0, 0))
            )
        );
        var before2 = Layer(doc, 2);

        var r = await doc.ExecuteAsync(
            new RotateLayersCommand(ImmutableArray.Create(new LayerId(1)), RotationKind.Cw90),
            null,
            ct
        );
        Assert.True(r.Succeeded);

        Assert.Same(before2, Layer(doc, 2)); // background untouched
        Assert.Equal(new SizeI(200, 200), doc.CurrentRevision.CanvasSize); // canvas untouched

        var a = Layer(doc, 1);
        Assert.Equal(new SizeI(20, 40), a.Surface.Size); // dims swapped (h, w)
        // Content center (30+20, 50+10) = (50, 60) preserved: newOffset = (40, 40); center = (40+10, 40+20).
        Assert.Equal(new PointI(40, 40), a.Offset);
    }

    [Fact]
    public async Task RotateLayer_EmptyTargets_FailsTyped()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(64, 64), ColorDepth.Bpc8, Raster(1, Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc8), new PointI(0, 0)))
        );

        var r = await doc.ExecuteAsync(new RotateLayersCommand(ImmutableArray<LayerId>.Empty, RotationKind.Cw90), null, ct);
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(InvalidTransformException), r.Failure!.Code);
    }

    // ---- pool balance -----------------------------------------------------------------------------

    [Fact]
    public async Task RotateFlipThenClose_BalancesPool()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(300, 200), ColorDepth.Bpc8, Raster(1, Noise(rt, 300, 200, ColorDepth.Bpc8, 99u), new PointI(0, 0)))
        );
        long baseline = rt.Store.Pool.ResidentBytes;

        Assert.True((await doc.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), null, ct)).Succeeded);
        Assert.True((await doc.ExecuteAsync(new FlipCanvasCommand(FlipAxis.Horizontal), null, ct)).Succeeded);

        await doc.CloseAsync();
        Assert.Equal(baseline, rt.Store.Pool.ResidentBytes); // every rented tile released
    }

    // ---- masks: what lies past a mask's surface is its default value -------------------------------

    private static TileSurface Opaque(EngineRuntime rt, SizeI size) =>
        TileSurface.CreateUniform(size, TileFormat.Bgra8, 0xFF336699ul, rt.Store);

    private static LayerMask UniformMask(EngineRuntime rt, SizeI size, byte value, byte outside, PointI offset = default) =>
        new(
            MaskSurface.FromSurface(TileSurface.CreateUniform(size, TileFormat.Alpha8, value, rt.Store)),
            outside,
            offset,
            enabled: true,
            linkedToLayer: true
        );

    private static async Task<int[]> Alphas(Document doc, DocumentCommand command)
    {
        var ct = TestContext.Current.CancellationToken;
        var result = await doc.ExecuteAsync(command, null, ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
        var size = doc.CurrentRevision.CanvasSize;
        using var pin = doc.PinForComposite();
        using var read = doc.Composite.ReadCompositeRegion(
            pin.Revision,
            pin.Stamp,
            new RectI(0, 0, size.Width, size.Height),
            ct: ct
        );
        var alphas = new int[size.Width * size.Height];
        for (int i = 0; i < alphas.Length; i++)
            alphas[i] = read.Pixels[(i * 4) + 3];
        return alphas;
    }

    public static TheoryData<string> MaskedCommands =>
        ["canvas", "straighten", "layer", "free", "free-scale", "perspective", "image-size", "trim"];

    private static DocumentCommand MaskedCommand(string name) =>
        name switch
        {
            "canvas" => new RotateCanvasCommand(RotationKind.Arbitrary, 45),
            "straighten" => new CropCommand(new RectD(20, 20, 100, 100), 10, false, ResampleFilter.Bicubic),
            "layer" => new RotateLayersCommand([new LayerId(1)], RotationKind.Arbitrary, 30),
            "free" => new LayerTransformCommand(
                [new LayerId(1)],
                Matrix3x2D.Rotation(0.5, new PointD(75, 75)),
                ResampleFilter.Bicubic
            ),
            "free-scale" => new LayerTransformCommand([new LayerId(1)], Matrix3x2D.Scale(1.3, 0.9), ResampleFilter.Bicubic),
            "perspective" => new LayerHomographyTransformCommand(
                [new LayerId(1)],
                new Homography(1, 0.1, 3, 0.05, 1, 2, 0.0002, 0.0001, 1),
                ResampleFilter.Bicubic
            ),
            "image-size" => new ResizeImageCommand(new SizeI(97, 113), ResampleFilter.Bicubic),
            _ => new CropCommand(new RectD(0, 0, 60, 60), 0, true, ResampleFilter.Bicubic),
        };

    // A mask that reveals everything, inside its surface and past it, changes nothing, however it is moved. It lies
    // inside the canvas, so its edges are not the picture's.
    [Theory]
    [MemberData(nameof(MaskedCommands))]
    public async Task ARevealAllMask_HidesNothingAfterAnyTransform(string name)
    {
        await using var rt = NewRuntime();
        var canvas = new SizeI(150, 150);
        var offset = new PointI(-125, -125);
        async Task<int[]> Run(LayerMask? mask)
        {
            var layer = Raster(1, Opaque(rt, new SizeI(400, 400)), offset, mask);
            return await Alphas(DocFromRevision(rt, Rev(canvas, ColorDepth.Bpc8, layer)), MaskedCommand(name));
        }

        var bare = await Run(null);
        var masked = await Run(UniformMask(rt, new SizeI(70, 60), 255, 255, new PointI(65, 70)));

        Assert.Contains(255, bare);
        Assert.Equal(bare, masked);
    }

    // The opposite mask, which hides past its surface, still ends where the turned surface ends.
    [Fact]
    public async Task AMaskThatHidesOutsideItsSurface_StillDoesAfterARotation()
    {
        await using var rt = NewRuntime();
        var layer = Raster(
            1,
            Opaque(rt, new SizeI(400, 400)),
            new PointI(-125, -125),
            UniformMask(rt, new SizeI(60, 60), 255, 0, new PointI(45, 45))
        );
        var doc = DocFromRevision(rt, Rev(new SizeI(150, 150), ColorDepth.Bpc8, layer));

        var alphas = await Alphas(doc, new RotateCanvasCommand(RotationKind.Arbitrary, 45));

        int width = doc.CurrentRevision.CanvasSize.Width;
        int middle = width / 2;
        Assert.Equal(255, alphas[(middle * width) + middle]);
        Assert.Equal(0, alphas[((middle - 28) * width) + middle - 28]); // inside the bounding box, outside the turned mask
        Assert.InRange(alphas.Sum(a => a / 255.0), 3500, 3700);
    }
}
