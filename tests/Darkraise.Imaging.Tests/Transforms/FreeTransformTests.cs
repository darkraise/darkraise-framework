using System.Collections.Immutable;
using System.IO;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// FR-XFRM-05 Free Transform (doc 08): affine session (latest-wins matrix, non-invertible dropped, light
// dirty-rect preview), the numeric==interactive shared commit path, per-type application (raster resample
// with un-clipped off-canvas offset, linked-mask follow, selection-pixels float, group recurse, dormant
// typed rejection), lock enforcement at begin, the auto-Lanczos minification predicate, and cancel-restore.
public sealed class FreeTransformTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba Green = new(0, 255, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon Common(
        uint id,
        LayerMask? mask = null,
        LayerLocks locks = LayerLocks.None
    ) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            locks,
            false,
            mask,
            LayerEffectStack.Empty,
            id
        );

    private static ulong Pack(ColorRgba c) =>
        (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    private static RasterLayer UniformRaster(
        uint id,
        ColorRgba color,
        SizeI size,
        TileStore store,
        PointI offset = default,
        LayerMask? mask = null,
        LayerLocks locks = LayerLocks.None
    ) =>
        new(
            Common(id, mask, locks),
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
        PointI offset = default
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
        return new RasterLayer(Common(id), surface, offset);
    }

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        DocumentSelection selection,
        params LayerNode[] layers
    )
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

    private static TransformDescriptor Layers(params uint[] ids)
    {
        var b = ImmutableArray.CreateBuilder<LayerId>(ids.Length);
        foreach (var id in ids)
            b.Add(new LayerId(id));
        return new TransformDescriptor { Target = TransformTarget.Layers(b.ToImmutable()) };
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

    // Deterministic byte image of a raster layer (offset + size + every tile, uniform or materialized) for
    // the bit-identical commit assertion.
    private static byte[] LayerSignature(Document doc, LayerId id)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        var s = layer.Surface;
        using var ms = new MemoryStream();

        void W(int v)
        {
            ms.WriteByte((byte)(v & 0xFF));
            ms.WriteByte((byte)((v >> 8) & 0xFF));
            ms.WriteByte((byte)((v >> 16) & 0xFF));
            ms.WriteByte((byte)((v >> 24) & 0xFF));
        }

        W(layer.Offset.X);
        W(layer.Offset.Y);
        W(s.Size.Width);
        W(s.Size.Height);
        var (tilesX, tilesY) = TileMath.TileCount(s.Size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            if (s.TryGetUniform(tile, out ulong u))
            {
                ms.WriteByte(0);
                for (int k = 0; k < 8; k++)
                    ms.WriteByte((byte)((u >> (k * 8)) & 0xFF));
            }
            else
            {
                ms.WriteByte(1);
                using var lease = s.ReadTile(tile);
                foreach (var by in lease.Pixels)
                    ms.WriteByte(by);
            }
        }
        return ms.ToArray();
    }

    // ── Brief Step 1: numeric entry and interactive drag share one commit path ───────────────────

    [Fact]
    public async Task NumericAndInteractive_SameMatrix_ProduceBitIdenticalCommit()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var m =
            Matrix3x2D.Translation(20, -10) * Matrix3x2D.Rotation(0.3) * Matrix3x2D.Scale(1.4, 0.9);

        // "Numeric entry": one matrix posted, then commit.
        var docA = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            SquareRaster(1, Red, new RectI(16, 16, 20, 20), canvas, engine.Store)
        );
        using (var s = docA.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(m));
            await s.CommitAsync(Ct);
        }

        // "Interactive drag": intermediate matrices, ending at the SAME final matrix, then commit. Because
        // commit replays only the latest matrix from the pinned baseline, the intermediates cannot compound.
        var docB = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            SquareRaster(1, Red, new RectI(16, 16, 20, 20), canvas, engine.Store)
        );
        using (var s = docB.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(5, 5)));
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Rotation(0.1)));
            s.Update(InteractiveInput.AffineMatrix(m));
            await s.CommitAsync(Ct);
        }

        Assert.Equal(LayerSignature(docA, new LayerId(1)), LayerSignature(docB, new LayerId(1)));
    }

    // ── Non-invertible update is dropped silently; the last valid matrix commits ──────────────────

    [Fact]
    public async Task Update_NonInvertibleMatrix_Dropped_LastValidCommits()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store)
        );

        using (var s = doc.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(5, 0))); // valid
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Scale(0, 0))); // singular: dropped, no throw
            var result = await s.CommitAsync(Ct);
            Assert.True(result.Succeeded);
        }

        // The dropped singular matrix left the last valid (translate by 5) standing.
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(5, 0), layer.Offset);
    }

    // ── Raster resample: marker lands at the translated position, offset never canvas-clipped ─────

    [Fact]
    public async Task Transform_Translate_MarkerLands_OffsetOffCanvasSurvives_InverseRestores()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            SquareRaster(1, Red, new RectI(10, 10, 8, 8), canvas, engine.Store)
        );

        // Push the whole layer far off-canvas: offset := transformed-AABB origin, NOT clamped to the canvas.
        using (var s = doc.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(100, 50)));
            await s.CommitAsync(Ct);
        }
        var moved = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(100, 50), moved.Offset); // off-canvas (canvas is 64×64), un-clipped
        // The interior marker pixel survives at the transformed canvas position (canvas 113,63 → off-canvas).
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, new LayerId(1), 113, 63));

        // Inverse transform brings the layer (and its off-canvas pixels) exactly back.
        using (var s = doc.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(-100, -50)));
            await s.CommitAsync(Ct);
        }
        var back = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), back.Offset);
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, new LayerId(1), 13, 13));
    }

    // ── Offset derivation from a rotated AABB yields a negative origin, not a zero-clamp ──────────

    [Fact]
    public async Task Transform_Rotate90AboutOrigin_ProducesNegativeOffset()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store)
        );

        using (var s = doc.BeginTransform(Layers(1)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Rotation(Math.PI / 2)));
            await s.CommitAsync(Ct);
        }

        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.True(layer.Offset.X < 0, $"expected negative X offset, got {layer.Offset.X}");
        Assert.InRange(layer.Offset.X, -65, -63); // rotating a 64-wide layer about (0,0)
    }

    // ── Linked mask follows the layer; unlinked mask stays put (per-layer transform, PS behavior) ─

    [Fact]
    public async Task Transform_LinkedMaskFollows_UnlinkedMaskStays()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var linked = new LayerMask(
            MaskSurface.CreateUniform(canvas, 255),
            255,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var unlinked = new LayerMask(
            MaskSurface.CreateUniform(canvas, 255),
            255,
            new PointI(3, 4),
            enabled: true,
            linkedToLayer: false
        );
        var l1 = UniformRaster(1, Red, canvas, engine.Store, mask: linked);
        var l2 = UniformRaster(2, Green, canvas, engine.Store, mask: unlinked);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, l1, l2);
        var unlinkedSurfaceBefore = l2.Mask!.Surface;

        using (var s = doc.BeginTransform(Layers(1, 2)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(20, 0)));
            await s.CommitAsync(Ct);
        }

        var layer1 = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(20, 0), layer1.Offset);
        Assert.Equal(new PointI(20, 0), layer1.Mask!.Offset); // linked mask followed the layer

        var layer2 = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(2))!;
        Assert.Equal(new PointI(20, 0), layer2.Offset);
        Assert.Equal(new PointI(3, 4), layer2.Mask!.Offset); // unlinked mask kept its placement
        Assert.Same(unlinkedSurfaceBefore, layer2.Mask.Surface); // and its pixels (no resample)
    }

    // ── Group target recurses over its raster descendants with the same map ───────────────────────

    [Fact]
    public async Task Transform_Group_RecursesOverDescendants()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var child = UniformRaster(1, Red, canvas, engine.Store);
        var group = new GroupLayer(Common(2), ImmutableArray.Create<LayerNode>(child));
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, group);

        using (var s = doc.BeginTransform(Layers(2)))
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(20, 0)));
            await s.CommitAsync(Ct);
        }

        var movedChild = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(20, 0), movedChild.Offset);
    }

    // ── Selection pixels float: transform the selection contents, hole at source, selection follows ─

    [Fact]
    public async Task Transform_SelectionPixels_Translate_MovesFloat_HoleAtSource()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var source = SquareRaster(1, Red, new RectI(10, 10, 10, 10), canvas, engine.Store);
        var selectionMask = RectMask(canvas, new RectI(10, 10, 10, 10), engine.Store);
        var selection = new DocumentSelection(
            SelectionState.FromMask(selectionMask, 1),
            null,
            null
        );
        var doc = DocWith(engine, canvas, selection, source);

        using (
            var s = doc.BeginTransform(
                new TransformDescriptor { Target = TransformTarget.SelectionPixels(new LayerId(1)) }
            )
        )
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(30, 0)));
            await s.CommitAsync(Ct);
        }

        // Hole at the old location (fully-selected opaque content cut to transparent).
        Assert.Equal(0, ReadPixel(doc, new LayerId(1), 15, 15).A);
        // Opaque red at the transformed location (float over transparent backdrop reconstructs the original).
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, new LayerId(1), 45, 15));
        // The selection followed the transformed coverage.
        Assert.Equal(new RectI(40, 10, 10, 10), doc.CurrentRevision.Selection.Active.Bounds);
    }

    // ── Lock enforcement at begin (position/pixels × transform) ───────────────────────────────────

    [Fact]
    public async Task BeginTransform_PositionLockedLayer_ThrowsAtBegin()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store, locks: LayerLocks.Position)
        );
        Assert.Throws<LayerLockedException>(() => doc.BeginTransform(Layers(1)));
    }

    [Fact]
    public async Task BeginTransform_PixelsLockedLayer_ThrowsAtBegin()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store, locks: LayerLocks.Pixels)
        );
        Assert.Throws<LayerLockedException>(() => doc.BeginTransform(Layers(1)));
    }

    // ── Empty carrier (adapter present, no content to bound) → typed rejection ────────────────────

    // FR-DOC-12 gave PlacedContent the T6 adapter, so a placed layer is no longer rejected as
    // untransformable. One carrying no source has no ink bounds, so it fails at the handles box exactly
    // like an empty text layer does — the transform still has nothing to act on.
    [Fact]
    public async Task BeginTransform_PlacedLayerWithNoSource_ThrowsEmptyTarget()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var placed = new PlacedLayer(Common(1), PlacedContent.Empty);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, placed);

        var ex = Assert.Throws<InvalidTransformException>(() => doc.BeginTransform(Layers(1)));
        Assert.Equal(TransformErrorReason.EmptyTarget, ex.Reason);
    }

    // ── Homography begins live for a Layers target (X9; behavior pinned by PerspectiveTransformTests) ─

    [Fact]
    public async Task BeginTransform_Homography_BeginsAndCancelRestores()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store)
        );
        var before = doc.CurrentRevision;

        using (
            var s = doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.Layers([new LayerId(1)]),
                    Kind = TransformKind.Homography,
                }
            )
        )
        {
            s.Cancel();
        }

        Assert.Same(before, doc.CurrentRevision);
    }

    // ── Auto-Lanczos predicate: default Bicubic upgrades at ≥2× minification (≤0.5 forward scale) ──

    [Fact]
    public void CommitFilterFor_AutoUpgradesToLanczos_AtMinificationBoundary()
    {
        // Pure predicate — no engine needed.
        // Boundary: exactly 0.5 forward scale on an axis (2× minification) upgrades.
        Assert.Equal(
            ResampleFilter.Lanczos3,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, Matrix3x2D.Scale(0.5, 1))
        );
        Assert.Equal(
            ResampleFilter.Lanczos3,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, Matrix3x2D.Scale(1, 0.5))
        );
        // Just above the boundary stays Bicubic.
        Assert.Equal(
            ResampleFilter.Bicubic,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, Matrix3x2D.Scale(0.51, 1))
        );
        Assert.Equal(
            ResampleFilter.Bicubic,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, Matrix3x2D.Scale(1, 1))
        );
        // Rotation preserves scale magnitude (no minification) → no upgrade.
        Assert.Equal(
            ResampleFilter.Bicubic,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, Matrix3x2D.Rotation(0.7))
        );
        // An explicitly non-Bicubic request is honoured verbatim even under heavy minification.
        Assert.Equal(
            ResampleFilter.Nearest,
            PerTypeTransform.CommitFilterFor(ResampleFilter.Nearest, Matrix3x2D.Scale(0.1, 0.1))
        );
    }

    // ── Cancel restores the pinned baseline ───────────────────────────────────────────────────────

    [Fact]
    public async Task Cancel_RestoresBaseline()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store)
        );
        var before = doc.CurrentRevision;

        var s = doc.BeginTransform(Layers(1));
        s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Rotation(0.3)));
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(
            new PointI(0, 0),
            ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset
        );
        s.Dispose();
    }

    // ── Pool balance: a selection-pixels transform + close returns the pool to baseline (no leak,
    //    no double-release of the FloatingPixels lift) ───────────────────────────────────────────

    [Fact]
    public async Task Transform_SelectionPixels_CommitThenClose_ReturnsPoolToBaseline()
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

        using (
            var brush = doc.BeginBrushStroke(
                new BrushStrokeDescriptor
                {
                    Tool = BrushToolKind.Brush,
                    Target = new PaintTarget(id, PaintTargetKind.LayerPixels),
                    Foreground = Red,
                    Brush = new BrushParameters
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
                    new StrokePoint(new PointD(80, 80), 1f, PointerKind.Mouse, 0)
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

        using (
            var s = doc.BeginTransform(
                new TransformDescriptor { Target = TransformTarget.SelectionPixels(id) }
            )
        )
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(40, 0)));
            await s.CommitAsync(Ct);
        }

        Assert.True(pool.ResidentBytes > 0);
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── 16-bit smoke: an arbitrary affine commits on a 16-bpc document without faulting ───────────

    [Fact]
    public async Task Transform_16Bit_Smoke()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc16,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        CommandResult result;
        using (
            var s = doc.BeginTransform(
                new TransformDescriptor { Target = TransformTarget.Layers([id]) }
            )
        )
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Rotation(0.2, new PointD(64, 64))));
            result = await s.CommitAsync(Ct);
        }

        Assert.True(result.Succeeded);
        Assert.Equal(PixelDepth.Unorm16, doc.CurrentRevision.Format.Depth);
    }

    // ── Dirty region: a commit touches only the vacated ∪ arriving footprint ─────────────────────

    [Fact]
    public async Task CommittingATransform_DirtiesOnlyTheOldAndNewFootprint()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var raster = UniformRaster(
            1,
            Red,
            new SizeI(512, 512),
            engine.Store,
            offset: new PointI(600, 600)
        );
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, raster);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(
            new LayerTransformCommand(
                [new LayerId(1)],
                Matrix3x2D.Translation(400, 200),
                ResampleFilter.Bicubic
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(600, 600, 912, 712), dirty);
    }

    // A carrier whose ink is not derivable from placement keeps the conservative answer: the commit
    // composes the map into the content instead of resampling, and nothing in the tree says where the
    // glyphs land.
    [Fact]
    public async Task CommittingATransformOnATextLayer_FallsBackToTheWholeCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var text = new TextLayer(
            Common(1),
            new TextContent
            {
                Kind = TextKind.Point,
                Text = "Hg",
                Style = new TextStyle
                {
                    FontFamily = "Segoe UI",
                    Weight = new FontWeight(400),
                    Style = Darkraise.Imaging.Text.FontStyle.Normal,
                    SizePt = 40,
                    Color = new ColorRgba(0, 0, 0, 255),
                    Alignment = TextAlignment.Left,
                },
                Anchor = new PointD(20, 30),
            }
        );
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, text);
        RectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(
            new LayerTransformCommand(
                [new LayerId(1)],
                Matrix3x2D.Translation(40, 40),
                ResampleFilter.Bicubic
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(0, 0, 4000, 3000), dirty);
    }

    [Fact]
    public async Task TransformingAFloatedSelection_DirtiesOnlyTheLiftAndItsLanding()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Red, canvas, engine.Store)
        );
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
        var result = await doc.ExecuteAsync(
            new FloatTransformCommand(
                floating,
                Matrix3x2D.Translation(300, 100),
                ResampleFilter.Bicubic
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new RectI(1000, 1000, 500, 300), dirty);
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
}
