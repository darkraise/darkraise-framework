using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tests.Goldens;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-03: Canvas Size (anchor-based re-anchoring, no resampling) and Reveal All (union-of-content
// re-expand), both routed through the shared CanvasReanchor helper.
public sealed class CanvasSizeTests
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

    // Filled (255) Alpha8 rect at [x0,y0)-[x1,y1) over an otherwise-empty (0) canvas-sized surface.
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
        var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int o = (ly * TileFormat.TileSize + lx) * 4;
        return (p[o], p[o + 1], p[o + 2], p[o + 3]);
    }

    private static ulong PackBgra16(ushort r, ushort g, ushort b, ushort a) =>
        (ulong)b | ((ulong)g << 16) | ((ulong)r << 32) | ((ulong)a << 48);

    // Uniform BGRA8 surface with a single marked pixel at (markX, markY): lets a composite probe
    // discriminate x from y, since an OriginShift axis swap lands the mark at a different, provably
    // wrong canvas position instead of merely producing an out-of-range read.
    private static TileSurface MarkedRaster(
        EngineRuntime rt,
        SizeI size,
        ulong background,
        int markX,
        int markY,
        ulong mark
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, background, rt.Store);
        using var writer = new SurfaceWriter(surface, rt.Store);
        var span = writer.GetTileSpan(
            new TileIndex(markX / TileFormat.TileSize, markY / TileFormat.TileSize)
        );
        int lx = markX % TileFormat.TileSize;
        int ly = markY % TileFormat.TileSize;
        int o = (ly * TileFormat.TileSize + lx) * TileFormat.Bgra8.BytesPerPixel;
        span[o] = (byte)mark;
        span[o + 1] = (byte)(mark >> 8);
        span[o + 2] = (byte)(mark >> 16);
        span[o + 3] = (byte)(mark >> 24);
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    // ---- Step-1 brief tests (adapted to the real APIs) ---------------------------------------------

    [Fact]
    public async Task CanvasSize_AnchorTopLeft_GrowsRightDown_LayersKeepAbsolutePositions()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(100, 100),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(30, 30), ColorDepth.Bpc8), new PointI(10, 10))
            )
        );

        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(300, 300),
                CanvasAnchor.TopLeft,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(10, 10), layer.Offset); // unchanged
        Assert.Equal(new SizeI(300, 300), doc.CurrentRevision.CanvasSize);
    }

    [Fact]
    public async Task CanvasSize_OverLimit_ThrowsDocumentLimit_BeforeMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(64, 64),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc8), new PointI(0, 0))
            )
        );
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(DocumentLimits.MaxAxisPixels + 1, 64),
                CanvasAnchor.TopLeft,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(DocumentLimitException), result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision); // document untouched
    }

    // ---- anchor geometry -----------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_AnchorCenter_Grow_OffsetsShiftByHalfDelta()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(100, 100),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(20, 20), ColorDepth.Bpc8), new PointI(5, 5))
            )
        );

        // 100x100 -> 140x140: delta 40 on each axis, Center anchor splits it in half (20, 20).
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(140, 140), CanvasAnchor.Center, extensionColor: null),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(140, 140), doc.CurrentRevision.CanvasSize);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(25, 25), layer.Offset); // (5,5) + (20,20)
        Assert.Equal(new SizeI(20, 20), layer.Surface.Size); // untouched, no resampling
    }

    [Fact]
    public async Task CanvasSize_Shrink_CropsWithoutResampling_LayerSurfaceRetained()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(100, 100),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(100, 100), ColorDepth.Bpc8), new PointI(0, 0))
            )
        );

        // BottomRight anchor shrink 100x100 -> 60x60: dx = dy = 60-100 = -40 (content shifts up-left so
        // its bottom-right corner stays flush with the new canvas's bottom-right corner).
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(60, 60),
                CanvasAnchor.BottomRight,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(60, 60), doc.CurrentRevision.CanvasSize);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(-40, -40), layer.Offset);
        // Non-destructive: the full 100x100 surface is retained, not clipped to the new canvas.
        Assert.Equal(new SizeI(100, 100), layer.Surface.Size);
    }

    // ---- selection remap -------------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_Grow_SelectionSurvivesAtShiftedPosition()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var selMask = PaintedFilled(rt, new SizeI(100, 100), 10, 10, 50, 50);
        var selection = new DocumentSelection(SelectionState.FromMask(selMask, 1), null, null);
        ulong versionBefore = selection.Active.Version;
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

        // Center anchor, 100x100 -> 140x140: dx = dy = 20.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(140, 140), CanvasAnchor.Center, extensionColor: null),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var active = doc.CurrentRevision.Selection.Active;
        Assert.True(active.IsActive);
        Assert.True(active.Version > versionBefore);
        Assert.Equal(new RectI(30, 30, 40, 40), active.Bounds); // (10,10)-(50,50) shifted by (20,20)
        Assert.Equal(new SizeI(140, 140), active.Mask.Size);
    }

    [Fact]
    public async Task CanvasSize_Shrink_ClipsSelectionAway_AutoDeselectsWithWarning()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        // Selected rect sits entirely in the band a TopLeft-anchored shrink crops away.
        var selMask = PaintedFilled(rt, new SizeI(100, 100), 80, 80, 100, 100);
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
            new ResizeCanvasCommand(new SizeI(50, 50), CanvasAnchor.TopLeft, extensionColor: null),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Contains(result.Warnings, w => w.Code == "SelectionEmptyAfterCanvasResize");
    }

    // ---- alpha channel remap ---------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_Grow_RemapsAlphaChannelAtShiftedPosition()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var channelMask = PaintedFilled(rt, new SizeI(100, 100), 0, 0, 20, 20);
        var channels = ImmutableArray.Create(
            new AlphaChannel(new ChannelId(1), "Spot", channelMask)
        );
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
                DocumentSelection.Empty,
                ImmutableArray<Guide>.Empty,
                channels
            )
        );

        // TopLeft anchor grow: dx = dy = 0, so the channel content should land at the same place.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(150, 150),
                CanvasAnchor.TopLeft,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var ch = doc.CurrentRevision.AlphaChannels.Single();
        Assert.Equal(new SizeI(150, 150), ch.Surface.Size);
        using (var lease = ch.Surface.Surface.ReadTile(new TileIndex(0, 0)))
        {
            Assert.Equal((byte)255, lease.Pixels[5 * TileFormat.TileSize + 5]); // inside painted rect
            Assert.Equal((byte)0, lease.Pixels[90 * TileFormat.TileSize + 90]); // outside
        }
    }

    // ---- extensionColor ---------------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_ExtensionColor_FillsOnlyOpaqueBottomLayer()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var bottomColor = PackBgra8(200, 100, 50, 255);
        var bottom = Raster(
            1,
            Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc8, bottomColor),
            new PointI(0, 0)
        );
        var top = Raster(2, Uniform(rt, new SizeI(20, 20), ColorDepth.Bpc8), new PointI(5, 5));
        var doc = DocFromRevision(rt, Rev(new SizeI(64, 64), ColorDepth.Bpc8, bottom, top));

        var extensionColor = new ColorRgba(1, 2, 3, 255);
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(128, 128), CanvasAnchor.TopLeft, extensionColor),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var filled = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), filled.Offset);
        Assert.Equal(new SizeI(128, 128), filled.Surface.Size);

        var oldPixel = ReadPixel(filled.Surface, 10, 10); // inside the original 64x64 content
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), oldPixel);

        var newPixel = ReadPixel(filled.Surface, 100, 100); // in the newly exposed band
        Assert.Equal(((byte)3, (byte)2, (byte)1, (byte)255), newPixel);

        // The non-bottom layer is unaffected beyond the ordinary offset shift (TopLeft: dx=dy=0).
        var topLayer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(2))!;
        Assert.Equal(new PointI(5, 5), topLayer.Offset);
        Assert.Equal(new SizeI(20, 20), topLayer.Surface.Size);
    }

    [Fact]
    public async Task CanvasSize_ExtensionColor_NoOpaqueBottomLayer_LeavesEveryLayerUntouched()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        // Bottom layer does not cover the full canvas, so it doesn't qualify as "opaque bottom".
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(64, 64),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(20, 20), ColorDepth.Bpc8), new PointI(5, 5))
            )
        );

        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(128, 128),
                CanvasAnchor.TopLeft,
                new ColorRgba(9, 9, 9, 255)
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(5, 5), layer.Offset);
        Assert.Equal(new SizeI(20, 20), layer.Surface.Size); // not extended/filled
    }

    // ---- Reveal All ---------------------------------------------------------------------------------

    [Fact]
    public async Task RevealAll_UnionOfNegativeOffsetLayer_GrowsCanvasAndNormalizesOffsets()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var background = Raster(
            1,
            Uniform(rt, new SizeI(50, 50), ColorDepth.Bpc8),
            new PointI(0, 0)
        );
        var overhanging = Raster(
            2,
            Uniform(rt, new SizeI(30, 30), ColorDepth.Bpc8),
            new PointI(-10, -10)
        );
        var doc = DocFromRevision(
            rt,
            Rev(new SizeI(50, 50), ColorDepth.Bpc8, background, overhanging)
        );

        var result = await doc.ExecuteAsync(new RevealAllCommand(), null, ct);

        Assert.True(result.Succeeded);
        // Union of (-10,-10,30,30) and (0,0,50,50) = (-10,-10,60,60).
        Assert.Equal(new SizeI(60, 60), doc.CurrentRevision.CanvasSize);

        var bg = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        var over = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(2))!;
        Assert.Equal(new PointI(10, 10), bg.Offset);
        Assert.Equal(new PointI(0, 0), over.Offset); // normalized to non-negative

        // Content bounds after the shift exactly fill the new canvas — nothing left off-canvas.
        var overBounds = new RectI(
            over.Offset.X,
            over.Offset.Y,
            over.Surface.Size.Width,
            over.Surface.Size.Height
        );
        var bgBounds = new RectI(
            bg.Offset.X,
            bg.Offset.Y,
            bg.Surface.Size.Width,
            bg.Surface.Size.Height
        );
        Assert.Equal(new RectI(0, 0, 60, 60), RectI.Union(overBounds, bgBounds));
    }

    [Fact]
    public async Task RevealAll_ContentAlreadyInside_IsNoOp()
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

        var result = await doc.ExecuteAsync(new RevealAllCommand(), null, ct);

        Assert.True(result.Succeeded);
        Assert.Same(before, doc.CurrentRevision);
    }

    // ---- refcount / pool balance ------------------------------------------------------------------

    [Fact]
    public async Task CanvasSizeThenClose_BalancesPool()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var bottomColor = PackBgra8(10, 20, 30, 255);
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(64, 64),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc8, bottomColor),
                    new PointI(0, 0)
                )
            )
        );
        long baseline = rt.Store.Pool.ResidentBytes;

        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(128, 128),
                CanvasAnchor.Center,
                new ColorRgba(5, 6, 7, 255)
            ),
            null,
            ct
        );
        Assert.True(result.Succeeded);

        await doc.CloseAsync();
        Assert.Equal(baseline, rt.Store.Pool.ResidentBytes);
    }

    // ---- rectangular resize: x/y axis discrimination ---------------------------------------------

    [Fact]
    public async Task CanvasSize_RectangularGrow_BottomRight_DiscriminatesAxes()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var backgroundColor = PackBgra8(40, 60, 80, 255);
        var markColor = PackBgra8(210, 180, 140, 255);
        // Mark sits at local (150, 40) inside the 200x100 layer: x and y are far apart so an
        // OriginShift axis swap lands the mark at a different, provably wrong canvas position.
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(200, 100),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    MarkedRaster(rt, new SizeI(200, 100), backgroundColor, 150, 40, markColor),
                    new PointI(0, 0)
                )
            )
        );

        // 200x100 -> 260x130: dw=60, dh=30 (distinct). BottomRight anchor: dx=dw=60, dy=dh=30.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(260, 130),
                CanvasAnchor.BottomRight,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(260, 130), doc.CurrentRevision.CanvasSize);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(60, 30), layer.Offset);

        var buffer = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);
        // Correct axis mapping: the mark lands at (150+60, 40+30) = (210, 70).
        Assert.Equal(210, buffer.SampleAt(210, 70, 0)); // R
        Assert.Equal(180, buffer.SampleAt(210, 70, 1)); // G
        Assert.Equal(140, buffer.SampleAt(210, 70, 2)); // B
        // A swapped-axis bug (dx=30, dy=60) would instead land the mark at (180, 100); asserting
        // that position stays background makes the swap fail this test outright.
        Assert.Equal(40, buffer.SampleAt(180, 100, 0));
        Assert.Equal(60, buffer.SampleAt(180, 100, 1));
        Assert.Equal(80, buffer.SampleAt(180, 100, 2));
    }

    [Fact]
    public async Task CanvasSize_RectangularShrink_BottomRight_DiscriminatesAxes()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var backgroundColor = PackBgra8(90, 110, 130, 255);
        var markColor = PackBgra8(5, 250, 15, 255);
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(300, 200),
                ColorDepth.Bpc8,
                Raster(
                    1,
                    MarkedRaster(rt, new SizeI(300, 200), backgroundColor, 250, 150, markColor),
                    new PointI(0, 0)
                )
            )
        );

        // 300x200 -> 240x160: dw=-60, dh=-40 (distinct). BottomRight anchor: dx=dw=-60, dy=dh=-40.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(240, 160),
                CanvasAnchor.BottomRight,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(240, 160), doc.CurrentRevision.CanvasSize);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(-60, -40), layer.Offset);
        Assert.Equal(new SizeI(300, 200), layer.Surface.Size); // non-destructive: full surface retained

        var buffer = GoldenSurfaces.CompositeToBuffer(doc.CurrentRevision);
        // Correct axis mapping: the mark lands at (250-60, 150-40) = (190, 110).
        Assert.Equal(5, buffer.SampleAt(190, 110, 0));
        Assert.Equal(250, buffer.SampleAt(190, 110, 1));
        Assert.Equal(15, buffer.SampleAt(190, 110, 2));
        // A swapped-axis bug (dx=-40, dy=-60) would instead land the mark at (210, 90); asserting
        // that position stays background makes the swap fail this test outright.
        Assert.Equal(90, buffer.SampleAt(210, 90, 0));
        Assert.Equal(110, buffer.SampleAt(210, 90, 1));
        Assert.Equal(130, buffer.SampleAt(210, 90, 2));
    }

    // ---- guide shift ------------------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_Grow_ShiftsGuidesByPerAxisDelta()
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
            new Guide(new GuideId(1), GuideOrientation.Horizontal, 15),
            new Guide(new GuideId(2), GuideOrientation.Vertical, 45)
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

        // 100x80 -> 150x100: dw=50, dh=20 (distinct). BottomRight anchor: dx=dw=50, dy=dh=20.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(150, 100),
                CanvasAnchor.BottomRight,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(150, 100), doc.CurrentRevision.CanvasSize);
        var horizontal = doc.CurrentRevision.Guides.Single(g => g.Id == new GuideId(1));
        var vertical = doc.CurrentRevision.Guides.Single(g => g.Id == new GuideId(2));
        Assert.Equal(35, horizontal.Position); // 15 + dy(20): horizontal guides shift by the y-delta
        Assert.Equal(95, vertical.Position); // 45 + dx(50): vertical guides shift by the x-delta
    }

    // ---- per-layer mask offset shift ---------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_Grow_ShiftsLayerMaskOffsetByPerAxisDelta()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var mask = new LayerMask(
            PaintedFilled(rt, new SizeI(40, 40), 5, 5, 35, 35),
            255,
            new PointI(7, 13),
            enabled: true,
            linkedToLayer: true
        );
        var doc = DocFromRevision(
            rt,
            Rev(
                new SizeI(80, 60),
                ColorDepth.Bpc8,
                Raster(1, Uniform(rt, new SizeI(80, 60), ColorDepth.Bpc8), new PointI(0, 0), mask)
            )
        );

        // 80x60 -> 150x110: dw=70, dh=50 (distinct). BottomRight anchor: dx=70, dy=50.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(
                new SizeI(150, 110),
                CanvasAnchor.BottomRight,
                extensionColor: null
            ),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(70, 50), layer.Offset); // layer offset shifts by (dx, dy)
        Assert.NotNull(layer.Mask);
        Assert.Equal(new PointI(77, 63), layer.Mask!.Offset); // (7,13) + (70,50): same delta as the layer
        Assert.Equal(new SizeI(40, 40), layer.Mask.Surface.Size); // untouched, no resampling
    }

    // ---- mixed grow/shrink extensionColor -----------------------------------------------------------

    [Fact]
    public async Task CanvasSize_MixedGrowShrink_TopLeft_ExtensionColor_FillsOnlyXBand()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        var bottomColor = PackBgra8(200, 100, 50, 255);
        var bottom = Raster(
            1,
            Uniform(rt, new SizeI(100, 80), ColorDepth.Bpc8, bottomColor),
            new PointI(0, 0)
        );
        var doc = DocFromRevision(rt, Rev(new SizeI(100, 80), ColorDepth.Bpc8, bottom));

        var extensionColor = new ColorRgba(9, 8, 7, 255);
        // Width grows (100->140) while height shrinks (80->50); TopLeft pins dx=dy=0 on both axes.
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(140, 50), CanvasAnchor.TopLeft, extensionColor),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(140, 50), doc.CurrentRevision.CanvasSize);
        var filled = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), filled.Offset);
        // The bottom layer's own surface only ever grows: height stays at the old 80 (never shrinks
        // to match the smaller canvas); width grows to cover the newly exposed columns.
        Assert.Equal(new SizeI(140, 80), filled.Surface.Size);

        var oldPixel = ReadPixel(filled.Surface, 90, 70); // inside the original 100x80 content
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), oldPixel);

        var xBandPixel = ReadPixel(filled.Surface, 120, 40); // new column, old row range: filled
        Assert.Equal(((byte)7, (byte)8, (byte)9, (byte)255), xBandPixel);

        // No y-band exists: even the old canvas's last row (79, beyond the new canvas's height of
        // 50) is still verbatim old content, never a separate vertical-extension fill.
        var stillOldRow = ReadPixel(filled.Surface, 10, 79);
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), stillOldRow);
    }

    // ---- 16-bit extensionColor fill ------------------------------------------------------------------

    [Fact]
    public async Task CanvasSize_ExtensionColor_16Bit_FillsExactExpandedChannels()
    {
        var ct = TestContext.Current.CancellationToken;
        var rt = NewRuntime();

        ulong bottomColor16 = PackBgra16(1000, 2000, 3000, 65535);
        var bottom = Raster(
            1,
            Uniform(rt, new SizeI(64, 64), ColorDepth.Bpc16, bottomColor16),
            new PointI(0, 0)
        );
        var doc = DocFromRevision(rt, Rev(new SizeI(64, 64), ColorDepth.Bpc16, bottom));

        var extensionColor = new ColorRgba(11, 22, 33, 255);
        var result = await doc.ExecuteAsync(
            new ResizeCanvasCommand(new SizeI(128, 128), CanvasAnchor.TopLeft, extensionColor),
            null,
            ct
        );

        Assert.True(result.Succeeded);
        var filled = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new SizeI(128, 128), filled.Surface.Size);

        var oldPixel = ReadPixel16(filled.Surface, 10, 10); // inside the original 64x64 content
        Assert.Equal(((ushort)3000, (ushort)2000, (ushort)1000, (ushort)65535), oldPixel);

        var newPixel = ReadPixel16(filled.Surface, 100, 100); // in the newly exposed band
        // DepthMath.Expand8To16 widens each 8-bit channel exactly: value * 257.
        Assert.Equal(
            ((ushort)(33 * 257), (ushort)(22 * 257), (ushort)(11 * 257), (ushort)65535),
            newPixel
        );
    }
}
