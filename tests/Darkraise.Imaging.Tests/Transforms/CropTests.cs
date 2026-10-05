using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tests.Goldens;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-01: Crop tool (crop + straighten, non-destructive by default). Step 2 (canvas re-anchor) is
// X4's CanvasReanchor.Remap; step 1 (straighten) is X5's ArbitraryRotate.Walker pivoted on the crop
// rect's own center instead of the canvas center; step 3 (deletePixelsOutside trim) reuses X4's
// TranslateSurface COW rebuild to shrink instead of grow.
public sealed class CropTests
{
    private static EngineRuntime NewRuntime() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Document DocFromRevision(EngineRuntime rt, DocumentRevision rev0) =>
        new(rt, DocumentId.New(), rev0);

    private static LayerCommon Common(uint id, LayerMask? mask = null) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            mask,
            LayerEffectStack.Empty,
            id
        );

    private static RasterLayer Raster(
        uint id,
        TileSurface surface,
        PointI offset,
        LayerMask? mask = null
    ) => new(Common(id, mask), surface, offset);

    private static TileSurface Uniform(
        EngineRuntime rt,
        SizeI size,
        ColorDepth depth,
        ulong fill = 0ul
    ) =>
        TileSurface.CreateUniform(
            size,
            DepthMath.ToTileFormat(depth, TileChannels.Bgra),
            fill,
            rt.Store
        );

    private static ulong PackBgra8(byte r, byte g, byte b, byte a) =>
        (ulong)b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    private static ulong PackBgra16(ushort r, ushort g, ushort b, ushort a) =>
        (ulong)b | ((ulong)g << 16) | ((ulong)r << 32) | ((ulong)a << 48);

    private static DocumentRevision Rev(
        SizeI canvas,
        ColorDepth depth,
        params LayerNode[] children
    ) =>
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

    private static MaskSurface PaintedFilled(
        EngineRuntime rt,
        SizeI size,
        int x0,
        int y0,
        int x1,
        int y1
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, rt.Store);
        using var writer = new SurfaceWriter(surface, rt.Store);
        foreach (var tile in TileMath.TilesCovering(new RectI(x0, y0, x1 - x0, y1 - y0)))
        {
            var span = writer.GetTileSpan(tile);
            int tileX0 = tile.X * TileFormat.TileSize;
            int tileY0 = tile.Y * TileFormat.TileSize;
            for (int y = Math.Max(y0, tileY0); y < Math.Min(y1, tileY0 + TileFormat.TileSize); y++)
            for (int x = Math.Max(x0, tileX0); x < Math.Min(x1, tileX0 + TileFormat.TileSize); x++)
                span[(y - tileY0) * TileFormat.TileSize + (x - tileX0)] = 255;
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(result);
    }

    private static RasterLayer Layer(Document doc, uint id) =>
        (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;

    private static (byte B, byte G, byte R, byte A) ReadPixel(TileSurface s, int x, int y)
    {
        int tx = x / TileFormat.TileSize,
            ty = y / TileFormat.TileSize;
        int lx = x % TileFormat.TileSize,
            ly = y % TileFormat.TileSize;
        using var lease = s.ReadTile(new TileIndex(tx, ty));
        int o = (ly * TileFormat.TileSize + lx) * s.Format.BytesPerPixel;
        var p = lease.Pixels;
        return (p[o], p[o + 1], p[o + 2], p[o + 3]);
    }

    private static (ushort B, ushort G, ushort R, ushort A) ReadPixel16(TileSurface s, int x, int y)
    {
        int tx = x / TileFormat.TileSize,
            ty = y / TileFormat.TileSize;
        int lx = x % TileFormat.TileSize,
            ly = y % TileFormat.TileSize;
        using var lease = s.ReadTile(new TileIndex(tx, ty));
        var p = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int o = (ly * TileFormat.TileSize + lx) * 4;
        return (p[o], p[o + 1], p[o + 2], p[o + 3]);
    }

    // ---- Step-1 brief test (adapted per controller amendments 1 & 3) -------------------------------
    // Zero-angle non-destructive crop is pure offset/canvas-size bookkeeping: it must not clone a
    // single tile, proven by SURFACE REFERENCE EQUALITY (stronger than the brief's tile-touch counter)
    // plus a stable pool ResidentBytes. RevealAll then round-trips the crop: because the layer's raster
    // content fills the whole original canvas (the "content-filling-canvas" fixture amendment 3 calls
    // for), the union RevealAll computes is exactly the original size, and — since neither crop nor
    // RevealAll ever resamples an ordinary raster layer — the SAME TileSurface instance survives the
    // entire round trip, the strongest possible proof of byte-exact restoration.
    [Fact]
    public async Task CropZeroAngle_NonDestructive_TouchesNoSurface_AndRevealAllRestoresByReference()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var original = Uniform(
            rt,
            new SizeI(100, 100),
            ColorDepth.Bpc8,
            PackBgra8(10, 20, 30, 255)
        );
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(100, 100), ColorDepth.Bpc8, Raster(1, original, new PointI(0, 0)))
        );
        long residentBefore = rt.Store.Pool.ResidentBytes;

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(20, 20, 60, 60),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(60, 60), doc.CurrentRevision.CanvasSize);
        var cropped = Layer(doc, 1);
        Assert.Same(original, cropped.Surface); // no clone: pure bookkeeping
        Assert.Equal(new PointI(-20, -20), cropped.Offset);
        Assert.Equal(residentBefore, rt.Store.Pool.ResidentBytes); // no tile rented

        var revealResult = await doc.ExecuteAsync(new RevealAllCommand(), null, ct);
        Assert.True(revealResult.Succeeded);
        Assert.Equal(new SizeI(100, 100), doc.CurrentRevision.CanvasSize); // content filled the crop
        Assert.Same(original, Layer(doc, 1).Surface); // still the exact same instance: byte-exact
    }

    // ---- deletePixelsOutside: trim + no-restore ----------------------------------------------------

    [Fact]
    public async Task CropDeletePixelsOutside_TrimsSurface_AndRevealAllIsNoOp()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(100, 100),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    Uniform(rt, new SizeI(100, 100), ColorDepth.Bpc8, PackBgra8(5, 6, 7, 255)),
                    new PointI(0, 0)
                )
            )
        );

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(20, 20, 60, 60),
                0,
                deletePixelsOutside: true,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(60, 60), doc.CurrentRevision.CanvasSize);
        var trimmed = Layer(doc, 1);
        Assert.Equal(new PointI(0, 0), trimmed.Offset);
        Assert.Equal(new SizeI(60, 60), trimmed.Surface.Size); // trimmed to exactly the new canvas
        var pixel = ReadPixel(trimmed.Surface, 30, 30);
        Assert.Equal(((byte)7, (byte)6, (byte)5, (byte)255), pixel); // content itself untouched

        var before = doc.CurrentRevision;
        var revealResult = await doc.ExecuteAsync(new RevealAllCommand(), null, ct);
        Assert.True(revealResult.Succeeded);
        Assert.Same(before, doc.CurrentRevision); // content bounds == canvas: nothing left to reveal
    }

    // ---- straighten + auto-crop: LargestInscribedRect fills the canvas with no transparent wedge ----

    [Fact]
    public async Task CropStraighten_ToLargestInscribedRect_FillsCanvasWithNoWedges()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        const int w = 300,
            h = 200;
        const double degrees = 12;
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(w, h),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    Uniform(rt, new SizeI(w, h), ColorDepth.Bpc8, PackBgra8(80, 120, 160, 255)),
                    new PointI(0, 0)
                )
            )
        );

        double radians = degrees * Math.PI / 180.0;
        var inscribed = TransformGeometry.LargestInscribedRect(new SizeD(w, h), radians, null);
        var snappedExpected = CropCommand.SnapRect(inscribed);

        var result = await doc.ExecuteAsync(
            new CropCommand(inscribed, degrees, deletePixelsOutside: false, ResampleFilter.Bicubic),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(
            new SizeI(snappedExpected.Width, snappedExpected.Height),
            doc.CurrentRevision.CanvasSize
        );

        var buffer = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);
        int cw = doc.CurrentRevision.CanvasSize.Width;
        int ch = doc.CurrentRevision.CanvasSize.Height;
        // Probe inset from the exact corners: the inscribed rect is mathematically TANGENT to the
        // rotated canvas boundary at its own corners, so the literal corner pixel is a razor's-edge
        // case sensitive to snap rounding and filter support radius. A modest inset instead proves
        // there is no large transparent wedge (a real bug leaves wedges many pixels deep, not one).
        const int inset = 6;
        foreach (
            var (x, y) in new[]
            {
                (inset, inset),
                (cw - 1 - inset, inset),
                (inset, ch - 1 - inset),
                (cw - 1 - inset, ch - 1 - inset),
            }
        )
            Assert.Equal(255, buffer.SampleAt(x, y, 3)); // alpha: fully opaque, no wedge
    }

    // ---- straighten pivot/angle correctness (the wedge test alone can't catch a skipped rotation: an
    // inscribed rect is always a strict subset of the original canvas, so an accidental no-op rotation
    // would still pass a uniform-color wedge check). A square marker directly proves the content
    // actually rotated about the CROP RECT's center by the requested angle, not the canvas's.

    [Fact]
    public async Task CropStraighten_RotatesContentAboutCropRectCenter()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        const int size = 200;
        var background = PackBgra8(10, 10, 10, 255);
        var marker = PackBgra8(250, 10, 10, 255);
        var surface = Uniform(rt, new SizeI(size, size), ColorDepth.Bpc8, background);
        using (var writer = new SurfaceWriter(surface, rt.Store))
        {
            // 30x30 marker centered at (55,55): 45px left and 45px above the pivot (100,100).
            foreach (var tile in TileMath.TilesCovering(new RectI(40, 40, 30, 30)))
            {
                var span = writer.GetTileSpan(tile);
                int tileX0 = tile.X * TileFormat.TileSize;
                int tileY0 = tile.Y * TileFormat.TileSize;
                for (
                    int y = Math.Max(40, tileY0);
                    y < Math.Min(70, tileY0 + TileFormat.TileSize);
                    y++
                )
                for (
                    int x = Math.Max(40, tileX0);
                    x < Math.Min(70, tileX0 + TileFormat.TileSize);
                    x++
                )
                {
                    int o = ((y - tileY0) * TileFormat.TileSize + (x - tileX0)) * 4;
                    span[o] = (byte)marker;
                    span[o + 1] = (byte)(marker >> 8);
                    span[o + 2] = (byte)(marker >> 16);
                    span[o + 3] = (byte)(marker >> 24);
                }
            }
            surface = writer.Complete(out var delta);
            delta.Dispose();
        }
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(size, size), ColorDepth.Bpc8, Raster(1, surface, new PointI(0, 0)))
        );

        // Crop rect == full canvas (pivot == canvas center too), so this test isolates rotation
        // correctness from the origin-shift bookkeeping already covered elsewhere. Nearest avoids any
        // interpolation blur so the marker's new position can be checked exactly.
        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(0, 0, size, size),
                90,
                deletePixelsOutside: false,
                ResampleFilter.Nearest
            ),
            null,
            ct
        );
        Assert.True(result.Succeeded);

        var buffer = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);
        // 90 deg about pivot (100,100): relative (-45,-45) -> (45,-45), i.e. new center (145, 55).
        Assert.Equal(250, buffer.SampleAt(145, 55, 0)); // R: the marker landed at the rotated position
        Assert.Equal(10, buffer.SampleAt(145, 55, 1));
        // The marker's OLD position (55,55) now shows background: it moved, not duplicated/smeared.
        Assert.Equal(10, buffer.SampleAt(55, 55, 0));
        Assert.Equal(10, buffer.SampleAt(55, 55, 1));
    }

    // ---- selection clips on crop -------------------------------------------------------------------

    [Fact]
    public async Task CropShrink_ClipsSelectionAway_AutoDeselectsWithWarning()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        // Selected rect sits entirely in the band the crop below removes (x,y in [0,20)).
        var selMask = PaintedFilled(rt, new SizeI(100, 100), 0, 0, 20, 20);
        var selection = new DocumentSelection(SelectionState.FromMask(selMask, 1), null, null);
        var root = GroupLayer
            .NewRoot(new SizeI(100, 100))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    Raster(1, Uniform(rt, new SizeI(100, 100), ColorDepth.Bpc8), new PointI(0, 0))
                )
            );
        var doc = DocFromRevision(
            rt,
            RevFull(
                new SizeI(100, 100),
                root,
                selection,
                ImmutableArray<Guide>.Empty,
                ImmutableArray<AlphaChannel>.Empty
            )
        );

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(20, 20, 60, 60),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Contains(result.Warnings, w => w.Code == "SelectionEmptyAfterCanvasResize");
    }

    // ---- guide shift (crop origin shift) -------------------------------------------------------------

    [Fact]
    public async Task CropShrink_ShiftsGuidesByCropOrigin()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var root = GroupLayer
            .NewRoot(new SizeI(100, 80))
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    Raster(1, Uniform(rt, new SizeI(100, 80), ColorDepth.Bpc8), new PointI(0, 0))
                )
            );
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Horizontal, 30),
            new Guide(new GuideId(2), GuideOrientation.Vertical, 50)
        );
        var doc = DocFromRevision(
            rt,
            RevFull(
                new SizeI(100, 80),
                root,
                DocumentSelection.Empty,
                guides,
                ImmutableArray<AlphaChannel>.Empty
            )
        );

        // Crop origin (15, 10): dx = -15, dy = -10.
        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(15, 10, 70, 60),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(70, 60), doc.CurrentRevision.CanvasSize);
        var horizontal = doc.CurrentRevision.Guides.Single(g => g.Id == new GuideId(1));
        var vertical = doc.CurrentRevision.Guides.Single(g => g.Id == new GuideId(2));
        Assert.Equal(20, horizontal.Position); // 30 + dy(-10)
        Assert.Equal(35, vertical.Position); // 50 + dx(-15)
    }

    // ---- degenerate / non-intersecting crop rect: typed failure before mutation --------------------

    [Fact]
    public async Task CropRect_OutsideCanvas_ThrowsTypedFailure_BeforeMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(50, 50),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(50, 50), ColorDepth.Bpc8), new PointI(0, 0))
            )
        );
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(200, 200, 30, 30),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(InvalidTransformException), result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task CropRect_ZeroSizeAfterSnap_ThrowsTypedFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(50, 50),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(50, 50), ColorDepth.Bpc8), new PointI(0, 0))
            )
        );

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(10, 10, 0.2, 0.2),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(InvalidTransformException), result.Failure!.Code);
    }

    // ---- 16-bit smoke --------------------------------------------------------------------------------

    [Fact]
    public async Task Crop16Bit_Smoke_PreservesPixelsAndOffset()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        ulong color16 = PackBgra16(1000, 2000, 3000, 65535);
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(80, 80),
                ColorDepth.Bpc16,
                Raster(
                    1,
                    Uniform(rt, new SizeI(80, 80), ColorDepth.Bpc16, color16),
                    new PointI(0, 0)
                )
            )
        );

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(10, 10, 40, 40),
                0,
                deletePixelsOutside: false,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(40, 40), doc.CurrentRevision.CanvasSize);
        var layer = Layer(doc, 1);
        Assert.Equal(new PointI(-10, -10), layer.Offset);
        var pixel = ReadPixel16(layer.Surface, 20, 20);
        Assert.Equal(((ushort)3000, (ushort)2000, (ushort)1000, (ushort)65535), pixel);
    }

    // ---- pool balance close (exercises straighten resample + trim writer paths) ----------------------

    [Fact]
    public async Task CropStraightenAndTrimThenClose_BalancesPool()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(120, 90),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    Uniform(rt, new SizeI(120, 90), ColorDepth.Bpc8, PackBgra8(1, 2, 3, 255)),
                    new PointI(0, 0)
                )
            )
        );
        long baseline = rt.Store.Pool.ResidentBytes;

        var result = await doc.ExecuteAsync(
            new CropCommand(
                new RectD(10, 10, 80, 60),
                8,
                deletePixelsOutside: true,
                ResampleFilter.Bicubic
            ),
            null,
            ct
        );
        Assert.True(result.Succeeded);

        await doc.CloseAsync();
        Assert.Equal(baseline, rt.Store.Pool.ResidentBytes);
    }
}
