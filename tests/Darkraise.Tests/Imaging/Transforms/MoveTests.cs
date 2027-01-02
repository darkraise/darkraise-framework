using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tests.Scheduling;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-09 Move tool (doc 08): offset-only fast path, nudge, auto-select hit test, floating pixels,
// Alt-drag duplicate, and the mask-follows-layer link rule — plus the mandated MaskBake offset fix.
public sealed class MoveTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba Green = new(0, 255, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon Common(
        uint id,
        LayerMask? mask = null,
        bool visible = true,
        float opacity = 1f,
        LayerLocks locks = LayerLocks.None
    ) => new(new LayerId(id), $"L{id}", visible, opacity, 1f, BlendMode.Normal, locks, false, mask, LayerEffectStack.Empty, id);

    private static ulong Pack(ColorRgba c) => (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    // A raster filled with one uniform color (no buffer tiles cloned).
    private static RasterLayer UniformRaster(
        uint id,
        ColorRgba color,
        SizeI size,
        TileStore store,
        PointI offset = default,
        LayerMask? mask = null,
        bool visible = true,
        float opacity = 1f,
        LayerLocks locks = LayerLocks.None
    ) =>
        new(
            Common(id, mask, visible, opacity, locks),
            TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(color), store),
            offset
        );

    // A transparent raster with one opaque colored rectangle painted into tile (0,0).
    private static RasterLayer SquareRaster(
        uint id,
        ColorRgba color,
        RectI square,
        SizeI size,
        TileStore store,
        PointI offset = default,
        bool visible = true,
        float opacity = 1f
    )
    {
        const int T = TileFormat.TileSize;
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = square.Y; y < square.Bottom; y++)
        for (int x = square.X; x < square.Right; x++)
        {
            int i = (y * T + x) * 4;
            span[i] = color.B;
            span[i + 1] = color.G;
            span[i + 2] = color.R;
            span[i + 3] = color.A;
        }
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return new RasterLayer(Common(id, null, visible, opacity), surface, offset);
    }

    private static Document DocWith(EngineRuntime engine, SizeI canvas, DocumentSelection selection, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static (int B, int G, int R, int A) ReadPixel(Document doc, LayerId id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx >> 8, ly >> 8));
        int idx = ((ly & 255) * 256 + (lx & 255)) * 4;
        var p = lease.Pixels;
        return (p[idx], p[idx + 1], p[idx + 2], p[idx + 3]);
    }

    // ── Step 1 brief tests (adapted per amendment 1) ─────────────────────────────────────────────

    [Fact]
    public async Task Move_WithoutSelection_RewritesOffsetOnly_ClonesNoTile()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[^1].Id;
        var surfaceBefore = ((RasterLayer)doc.CurrentRevision.FindLayer(id)!).Surface;
        long cloned0 = engine.Store.Diagnostics.TileBuffersCloned;

        using (var s = doc.BeginMove(new MoveDescriptor { Targets = [id] }))
        {
            s.Update(InteractiveInput.MoveDelta(new PointI(37, 12)));
            await s.CommitAsync(Ct);
        }

        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(new PointI(37, 12), layer.Offset);
        // Fence: an offset-only move rewrites placement, never pixels — the TileSurface object is carried
        // by reference across the revision and no tile buffer is cloned.
        Assert.Same(surfaceBefore, layer.Surface);
        Assert.Equal(cloned0, engine.Store.Diagnostics.TileBuffersCloned);
    }

    [Fact]
    public void LayerHitTest_ReturnsTopmostOpaqueLeaf()
    {
        using var store = new TestStore();
        var canvas = new SizeI(256, 256);
        var bottom = UniformRaster(1, Red, canvas, store.Store); // opaque everywhere
        var top = SquareRaster(2, Green, new RectI(100, 100, 10, 10), canvas, store.Store);
        var rev = Rev(store.Store, canvas, bottom, top);

        // Over the top layer's opaque square: the top leaf wins.
        Assert.Equal(
            new LayerId(2),
            LayerHitTest.TopmostAt(rev, new PointD(105, 105), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );
        // Over a transparent hole in the top layer: the pick falls through to the opaque bottom leaf.
        Assert.Equal(
            new LayerId(1),
            LayerHitTest.TopmostAt(rev, new PointD(50, 50), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );
    }

    // ── Auto-select edge cases (threshold / invisible / groups) ──────────────────────────────────

    [Fact]
    public void LayerHitTest_SkipsInvisibleAndZeroOpacityLayers()
    {
        using var store = new TestStore();
        var canvas = new SizeI(256, 256);
        var bottom = UniformRaster(1, Red, canvas, store.Store);
        var invisibleTop = SquareRaster(2, Green, new RectI(0, 0, 256, 256), canvas, store.Store, visible: false);
        var revInvisible = Rev(store.Store, canvas, bottom, invisibleTop);
        Assert.Equal(
            new LayerId(1),
            LayerHitTest.TopmostAt(revInvisible, new PointD(50, 50), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );

        var zeroOpacityTop = SquareRaster(3, Green, new RectI(0, 0, 256, 256), canvas, store.Store, opacity: 0f);
        var revZero = Rev(store.Store, canvas, bottom, zeroOpacityTop);
        Assert.Equal(
            new LayerId(1),
            LayerHitTest.TopmostAt(revZero, new PointD(50, 50), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );
    }

    [Fact]
    public void LayerHitTest_SkipsALayerCutToAHiddenOne()
    {
        using var store = new TestStore();
        var canvas = new SizeI(256, 256);
        var all = new RectI(0, 0, 256, 256);
        LayerNode bottom = UniformRaster(1, Red, canvas, store.Store);
        LayerNode clipped = SquareRaster(3, Green, all, canvas, store.Store);
        clipped = clipped.WithCommon(clipped.Common with { ClipsToBelow = true });

        LayerId? Hit(bool baseIsVisible) =>
            LayerHitTest.TopmostAt(
                Rev(store.Store, canvas, bottom, SquareRaster(2, Red, all, canvas, store.Store, visible: baseIsVisible), clipped),
                new PointD(50, 50),
                global::Darkraise.Imaging.Testing.TestEngines.Text
            );

        Assert.Equal(new LayerId(3), Hit(baseIsVisible: true));
        Assert.Equal(new LayerId(1), Hit(baseIsVisible: false));
    }

    [Fact]
    public void LayerHitTest_HonoursAlphaThreshold()
    {
        using var store = new TestStore();
        var canvas = new SizeI(256, 256);
        var faint = UniformRaster(1, new ColorRgba(0, 0, 255, 100), canvas, store.Store); // alpha 100
        var rev = Rev(store.Store, canvas, faint);

        Assert.Equal(
            new LayerId(1),
            LayerHitTest.TopmostAt(
                rev,
                new PointD(10, 10),
                global::Darkraise.Imaging.Testing.TestEngines.Text,
                alphaThreshold: 100
            )
        );
        Assert.Null(
            LayerHitTest.TopmostAt(
                rev,
                new PointD(10, 10),
                global::Darkraise.Imaging.Testing.TestEngines.Text,
                alphaThreshold: 101
            )
        );
    }

    [Fact]
    public void LayerHitTest_HiddenGroupPrunesChildren_VisibleGroupRecurses()
    {
        using var store = new TestStore();
        var canvas = new SizeI(256, 256);
        var bottom = UniformRaster(1, Red, canvas, store.Store);
        var square = SquareRaster(3, Green, new RectI(100, 100, 10, 10), canvas, store.Store);

        var hiddenGroup = new GroupLayer(
            Common(2, visible: false) with
            {
                BlendMode = BlendMode.PassThrough,
            },
            ImmutableArray.Create<LayerNode>(square)
        );
        var revHidden = Rev(store.Store, canvas, bottom, hiddenGroup);
        Assert.Equal(
            new LayerId(1),
            LayerHitTest.TopmostAt(revHidden, new PointD(105, 105), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );

        var visibleGroup = new GroupLayer(
            Common(2) with
            {
                BlendMode = BlendMode.PassThrough,
            },
            ImmutableArray.Create<LayerNode>(square)
        );
        var revVisible = Rev(store.Store, canvas, bottom, visibleGroup);
        Assert.Equal(
            new LayerId(3),
            LayerHitTest.TopmostAt(revVisible, new PointD(105, 105), global::Darkraise.Imaging.Testing.TestEngines.Text)
        );
    }

    // ── Nudge (MoveLayersCommand) + mask link rule ───────────────────────────────────────────────

    [Fact]
    public async Task Nudge_LinkedMask_MovesWithLayer()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var mask = new LayerMask(
            MaskSurface.CreateUniform(canvas, 255),
            255,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var raster = UniformRaster(1, Red, canvas, engine.Store, mask: mask);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(5, 7)), null, Ct);
        Assert.True(result.Succeeded);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(5, 7), layer.Offset);
        Assert.Equal(new PointI(5, 7), layer.Mask!.Offset); // linked mask follows
    }

    [Fact]
    public async Task Nudge_UnlinkedMask_KeepsOffset()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var mask = new LayerMask(
            MaskSurface.CreateUniform(canvas, 255),
            255,
            new PointI(3, 4),
            enabled: true,
            linkedToLayer: false
        );
        var raster = UniformRaster(1, Red, canvas, engine.Store, mask: mask);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);

        await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(5, 7)), null, Ct);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(5, 7), layer.Offset);
        Assert.Equal(new PointI(3, 4), layer.Mask!.Offset); // unlinked mask stays put
    }

    // ── Position-lock enforcement (session begin + nudge) ────────────────────────────────────────

    [Fact]
    public async Task Nudge_PositionLockedLayer_Fails()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var raster = UniformRaster(1, Red, canvas, engine.Store, locks: LayerLocks.Position);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(5, 7)), null, Ct);
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerLockedException), result.Failure!.Code);
    }

    [Fact]
    public async Task BeginMove_PositionLockedLayer_ThrowsAtBegin()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var raster = UniformRaster(1, Red, canvas, engine.Store, locks: LayerLocks.Position);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);

        Assert.Throws<LayerLockedException>(() => doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] }));
    }

    // ── Alt-drag duplicate: one "Duplicate & Move" entry, surfaces shared (COW) ───────────────────

    [Fact]
    public async Task AltDrag_DuplicatesAndMoves_InOneEntry_SharingSurface()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var raster = UniformRaster(1, Red, canvas, engine.Store);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        var original = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;

        using (var s = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)], DuplicateFirst = true }))
        {
            s.Update(InteractiveInput.MoveDelta(new PointI(30, 0)));
            await s.CommitAsync(Ct);
        }

        var children = doc.CurrentRevision.Root.Children;
        Assert.Equal(2, children.Length); // original + one duplicate from a single commit
        var kept = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), kept.Offset); // the original stays put
        var duplicate = (RasterLayer)children.Single(c => c.Id != new LayerId(1));
        Assert.Equal(new PointI(30, 0), duplicate.Offset); // the copy moved
        Assert.Same(original.Surface, duplicate.Surface); // COW: pixels shared by reference
    }

    // ── Floating pixels: lift → move → merge round-trip, byte-exact ───────────────────────────────

    [Fact]
    public async Task FloatMove_LiftsMovesAndMerges_HoleAtOld_PixelsAtNew()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var source = SquareRaster(1, Red, new RectI(10, 10, 10, 10), canvas, engine.Store);
        var selectionMask = RectMask(canvas, new RectI(10, 10, 10, 10), engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(selectionMask, 1), null, null);
        var doc = DocWith(engine, canvas, selection, source);

        using (var s = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)], FloatSelectionContents = true }))
        {
            s.Update(InteractiveInput.MoveDelta(new PointI(30, 0)));
            await s.CommitAsync(Ct);
        }

        // Hole at the old location (fully-selected opaque content, cut to transparent).
        Assert.Equal(0, ReadPixel(doc, new LayerId(1), 15, 15).A);
        // Opaque red at the new location (float over transparent backdrop reconstructs the original).
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, new LayerId(1), 45, 15));
        // The selection followed the move.
        Assert.Equal(new RectI(40, 10, 10, 10), doc.CurrentRevision.Selection.Active.Bounds);
    }

    // ── Cancel restores the pinned baseline ──────────────────────────────────────────────────────

    [Fact]
    public async Task Cancel_RestoresBaseline()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var raster = UniformRaster(1, Red, canvas, engine.Store);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        var before = doc.CurrentRevision;

        var s = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] });
        s.Update(InteractiveInput.MoveDelta(new PointI(10, 10)));
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(new PointI(0, 0), ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset);
        s.Dispose();
    }

    [Fact]
    public async Task ACommitCancelledBeforeItsPreviewLands_RestoresTheBaselineAndFreesTheGestureSlot()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, UniformRaster(1, Red, canvas, engine.Store));
        var before = doc.CurrentRevision;
        var descriptor = new MoveDescriptor { Targets = [new LayerId(1)] };
        using var cancellation = new CancellationTokenSource();
        var move = doc.BeginMove(descriptor);
        Task commit;
        using (new HeldWorkers(engine))
        {
            move.Update(InteractiveInput.MoveDelta(new PointI(10, 10)));
            commit = move.CommitAsync(cancellation.Token);
            await cancellation.CancelAsync();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => commit.WaitAsync(HangGuard.Timeout, Ct));

        Assert.Same(before, doc.CurrentRevision);
        Assert.Empty(doc.History.Snapshot.Entries);
        using var next = doc.BeginMove(descriptor);
        next.Update(InteractiveInput.MoveDelta(new PointI(3, 4)));
        Assert.True((await next.CommitAsync(Ct)).Succeeded);
        Assert.Equal(new PointI(3, 4), ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset);
    }

    [Fact]
    public async Task ACommitCancelledAfterItsPreviewLanded_AnnouncesTheBaseline()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, UniformRaster(1, Red, canvas, engine.Store));
        var before = doc.CurrentRevision;
        using var landed = new ManualResetEventSlim();
        DocumentChangedEventArgs? last = null;
        doc.Changed += (_, e) =>
        {
            last = e;
            landed.Set();
        };
        var move = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] });
        move.Update(InteractiveInput.MoveDelta(new PointI(10, 10)));
        Assert.True(landed.Wait(HangGuard.Timeout, Ct));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move.CommitAsync(new CancellationToken(canceled: true)));

        Assert.Same(before, doc.CurrentRevision);
        Assert.Same(before, last!.Revision);
        Assert.Equal(new RectI(0, 0, 64, 64), last.DirtyRegion);
    }

    // ── Pool balance: a floating move plus close returns the pool to baseline ─────────────────────

    [Fact]
    public async Task FloatMove_CommitThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        // Paint an opaque disc (clean, command-managed ownership), select a rectangle over it, float-move.
        using (
            var brush = doc.BeginBrushStroke(
                new Darkraise.Imaging.Ops.Paint.BrushStrokeDescriptor
                {
                    Tool = Darkraise.Imaging.Ops.Paint.BrushToolKind.Brush,
                    Target = new Darkraise.Imaging.Ops.Paint.PaintTarget(
                        id,
                        Darkraise.Imaging.Ops.Paint.PaintTargetKind.LayerPixels
                    ),
                    Foreground = Red,
                    Brush = new Darkraise.Imaging.Ops.Paint.BrushParameters
                    {
                        DiameterPx = 60,
                        Hardness = 1,
                        Opacity = 1f,
                        Flow = 1f,
                        SpacingFraction = 0.25f,
                    },
                }
            )
        )
        {
            brush.Update(
                InteractiveInput.Stroke(
                    new Darkraise.Imaging.Ops.Paint.StrokePoint(
                        new PointD(80, 80),
                        1f,
                        Darkraise.Imaging.Ops.Paint.PointerKind.Mouse,
                        0
                    )
                )
            );
            await brush.CommitAsync(Ct);
        }
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(70, 70, 20, 20)),
                SelectionCombineMode.Replace,
                antiAlias: false
            ),
            null,
            Ct
        );

        using (var s = doc.BeginMove(new MoveDescriptor { Targets = [id], FloatSelectionContents = true }))
        {
            s.Update(InteractiveInput.MoveDelta(new PointI(40, 0)));
            await s.CommitAsync(Ct);
        }

        Assert.True(pool.ResidentBytes > 0); // committed tiles resident while the doc is open
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── MANDATED STAGE-3 FIX: MaskBake honours the layer Offset (amendment 3) ─────────────────────

    // Doc 02 §Masks: a layer mask is canvas-anchored, so ApplyLayerMask must sample it at a pixel's
    // CANVAS coordinate — layer-local plus the layer Offset — exactly as the live compositor does. With a
    // layer offset of (10, 20) and a mask that reveals only canvas x < 32, a layer-local column baked to
    // opaque or transparent proves the offset is honoured (the pre-fix bug sampled at layer-local coords).
    [Fact]
    public async Task ApplyLayerMask_HonoursLayerOffset_WhenBaking()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var mask = new LayerMask(
            VerticalSplitMask(canvas, splitX: 32, engine.Store),
            0,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: false
        );
        var raster = UniformRaster(1, Red, canvas, engine.Store, offset: new PointI(10, 20), mask: mask);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);

        var result = await doc.ExecuteAsync(new ApplyLayerMaskCommand(new LayerId(1)), null, Ct);
        Assert.True(result.Succeeded);

        // Layer-local x maps to canvas x + 10. Mask reveals canvas x < 32 → layer-local x < 22.
        Assert.Equal(255, LayerLocalAlpha(doc, new LayerId(1), 15, 5)); // canvas 25 revealed
        Assert.Equal(255, LayerLocalAlpha(doc, new LayerId(1), 21, 5)); // canvas 31 revealed (boundary)
        Assert.Equal(0, LayerLocalAlpha(doc, new LayerId(1), 22, 5)); // canvas 32 hidden (boundary)
        Assert.Equal(0, LayerLocalAlpha(doc, new LayerId(1), 25, 5)); // canvas 35 hidden (pre-fix: revealed)
    }

    // ── Dirty region: a move touches only the old ∪ new footprint ────────────────────────────────

    [Fact]
    public async Task MovingASmallLayer_DirtiesOnlyItsOldAndNewFootprint()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(512, 512), engine.Store);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(400, 200)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 912, 712), dirty);
    }

    [Fact]
    public async Task MovingAGroup_DirtiesTheUnionOfItsDescendants()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var lower = UniformRaster(1, Red, new SizeI(256, 256), engine.Store);
        var upper = UniformRaster(2, Green, new SizeI(256, 256), engine.Store, offset: new PointI(1000, 500));
        var group = new GroupLayer(Common(10), ImmutableArray.Create<LayerNode>(lower, upper));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, group);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(10)], new PointI(100, 100)), null, Ct);

        // Descendants span (0,0)-(1256,756); moved by (100,100) they span (100,100)-(1356,856).
        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 1356, 856), dirty);
    }

    [Fact]
    public async Task MovingALayerPartlyOffCanvas_StillDirtiesTheOnCanvasPart()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(512, 512), engine.Store, offset: new PointI(-200, -100));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(-100, -50)), null, Ct);

        // The footprint spans (-300,-150)-(312,412); only the on-canvas part is dirty.
        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 312, 412), dirty);
    }

    [Fact]
    public async Task MovingALayerFullyOffCanvas_RecordsNothingAndNeverANegativeRect()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(512, 512), engine.Store, offset: new PointI(-2000, -2000));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(-500, -500)), null, Ct);

        Assert.True(result.Succeeded);
        // The move really happened; the footprint just never reaches the canvas.
        Assert.Equal(new PointI(-2500, -2500), ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset);
        // TilesCovering divides by the tile size with C# truncation toward zero, so an unclamped
        // negative region would name tiles that cannot exist rather than merely repainting too much.
        foreach (var tile in TileMath.TilesCovering(dirty))
            Assert.Fail($"a fully off-canvas move named tile ({tile.X},{tile.Y})");
        Assert.True(dirty.IsEmpty, $"expected an empty region, got {dirty}");
    }

    // A kind whose footprint is not derivable from placement must keep marking the whole canvas. Pinning
    // this is the point: a "cheap win" that measures one of these instead leaves stale ink behind on every
    // drag, and nothing else in the suite would notice.

    [Fact]
    public async Task MovingATextLayer_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var text = new TextLayer(Common(1), InkText("Hg", new PointD(20, 30)));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, text);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(40, 40)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task MovingAnAdjustmentLayer_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var adjustment = new AdjustmentLayer(Common(1), AdjustmentKind.Invert, new InvertParameters());
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, adjustment);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(40, 40)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task MovingAGroupHoldingAnAdjustment_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(256, 256), engine.Store);
        var adjustment = new AdjustmentLayer(Common(2), AdjustmentKind.Invert, new InvertParameters());
        var group = new GroupLayer(
            Common(10) with
            {
                BlendMode = BlendMode.PassThrough,
            },
            ImmutableArray.Create<LayerNode>(raster, adjustment)
        );
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, group);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        // A pass-through group's adjustment restyles the whole document beneath it, so the union of the
        // group's raster children would be a badly under-marked answer.
        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(10)], new PointI(40, 40)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task MovingAMeasurableAndAFallbackTarget_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(512, 512), engine.Store);
        var text = new TextLayer(Common(2), InkText("Hg", new PointD(20, 30)));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster, text);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(
            new MoveLayersCommand([new LayerId(1), new LayerId(2)], new PointI(400, 200)),
            null,
            Ct
        );

        // One unmeasurable target poisons the whole union: the raster's own (0,0,912,712) is not enough.
        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task MovingALayerWithADropShadow_DirtiesBeyondItsSurfaceUnion()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var shadow = new DropShadowEffect(
            new ColorRgba(0, 0, 0, 255),
            1f,
            DistancePx: 30,
            AngleDeg: 45,
            SizePx: 24,
            SpreadPct: 0f,
            BlendMode.Normal,
            Enabled: true
        );
        var effects = new LayerEffectStack(ImmutableArray.Create<LayerEffect>(shadow));
        var raster = new RasterLayer(
            Common(1) with
            {
                Effects = effects,
            },
            TileSurface.CreateUniform(new SizeI(512, 512), TileFormat.Bgra8, Pack(Red), engine.Store),
            new PointI(600, 600)
        );
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new MoveLayersCommand([new LayerId(1)], new PointI(400, 200)), null, Ct);

        Assert.True(result.Succeeded);
        // The shadow paints outside the surface, so the bare old-union-new box under-marks it. The grown
        // box must match the SAME reach the compositor inflates its work region by.
        int outset = LayerEffectRenderer.MeasureOutset(effects, 1.0);
        Assert.True(outset > 0, "the fixture must carry a shadow that actually reaches outside");
        var bare = new RectI(600, 600, 912, 712);
        Assert.Equal(new RectI(bare.X - outset, bare.Y - outset, bare.Width + (2 * outset), bare.Height + (2 * outset)), dirty);
        Assert.True(dirty.Width > bare.Width && dirty.Height > bare.Height);
    }

    // ── Dirty region: Alt-drag duplicate, and the floating-selection move ─────────────────────────

    [Fact]
    public async Task DuplicatingAndMoving_DirtiesTheSourceAndTheCopy()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(1, Red, new SizeI(512, 512), engine.Store, offset: new PointI(600, 600));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new DuplicateAndMoveCommand([new LayerId(1)], new PointI(400, 200)), null, Ct);

        // The source stays at (600,600)-(1112,1112) and the copy arrives at (1000,800)-(1512,1312).
        // Marking only the copy's arrival would give (1000,800,512,512) and leave the source's own box
        // unrepainted, where a clip re-base or a restacked blend changes the composite.
        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(600, 600, 912, 712), dirty);
    }

    [Fact]
    public async Task DuplicatingAndMovingATextLayer_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var text = new TextLayer(Common(1), InkText("Hg", new PointD(20, 30)));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, text);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(new DuplicateAndMoveCommand([new LayerId(1)], new PointI(40, 40)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task MovingAFloatedSelection_DirtiesOnlyTheLiftAndItsLanding()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, UniformRaster(1, Red, canvas, engine.Store));
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(1000, 1000, 200, 200)),
                SelectionCombineMode.Replace,
                antiAlias: false
            ),
            null,
            Ct
        );
        Assert.Equal(new RectI(1000, 1000, 200, 200), doc.CurrentRevision.Selection.Active.Bounds);

        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;
        using var floating = FloatingPixels.Lift(doc.CurrentRevision, new LayerId(1), engine.Store);
        var result = await doc.ExecuteAsync(new FloatMoveCommand(floating, new PointI(300, 100)), null, Ct);

        // The cut spans the lift at (1000,1000) and the merge spans it again at (1300,1100).
        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(1000, 1000, 500, 300), dirty);
    }

    private static TextContent InkText(string text, PointD anchor) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                Style = FontStyle.Normal,
                SizePt = 40,
                Color = new ColorRgba(0, 0, 0, 255),
                Alignment = TextAlignment.Left,
            },
            Anchor = anchor,
        };

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────

    private static int LayerLocalAlpha(Document doc, LayerId id, int lx, int ly)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx >> 8, ly >> 8));
        return lease.Pixels[(((ly & 255) * 256 + (lx & 255)) * 4) + 3];
    }

    private static MaskSurface RectMask(SizeI canvas, RectI rect, TileStore store)
    {
        const int T = TileFormat.TileSize;
        var baseSurface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = rect.Y; y < rect.Bottom; y++)
        for (int x = rect.X; x < rect.Right; x++)
            span[y * T + x] = 255;
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(surface);
    }

    private static MaskSurface VerticalSplitMask(SizeI canvas, int splitX, TileStore store)
    {
        const int T = TileFormat.TileSize;
        var baseSurface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = 0; y < canvas.Height; y++)
        for (int x = 0; x < splitX; x++)
            span[y * T + x] = 255;
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(surface);
    }

    private static DocumentRevision Rev(TileStore store, SizeI canvas, params LayerNode[] children) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(children.ToImmutableArray())
        );

    // Throwaway store for revision-only hit-test fixtures (no pool-balance assertions).
    private sealed class TestStore : IDisposable
    {
        public TileStore Store { get; } = TileStore.CreateForTests(1L << 30);

        public void Dispose() { }
    }
}
