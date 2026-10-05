using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// Clearing within a selection (the clear half of Cut, FR-EDIT-Cut). Every fixture here uses a
// STAIRCASE mask carrying one half-covered pixel: its tight bounds are the whole canvas while most of
// the canvas is unselected, so an implementation that clears the bounding box, or that treats any
// non-zero coverage as full, fails rather than passes.
public sealed class ClearSelectionTests
{
    private const int T = TileFormat.TileSize;

    // Alpha 200 rather than 255: a cut scales alpha by (255 − coverage), so a fully opaque source
    // could not tell that apart from an implementation that ASSIGNS the retained coverage.
    private static readonly ColorRgba Blue = new(0, 0, 255, 200);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon Common(uint id, LayerLocks locks = LayerLocks.None) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            locks,
            false,
            null,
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
        LayerLocks locks = LayerLocks.None
    ) =>
        new(
            Common(id, locks),
            TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(color), store),
            offset
        );

    // Coverage 255 where x <= y, plus a single half-covered pixel at (1,0) off the staircase. The
    // shape is asymmetric under both flips, so a transposed or mirrored read cannot pass by accident.
    private static MaskSurface Staircase(SizeI size, TileStore store)
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x <= y; x++)
            span[y * T + x] = 255;
        span[1] = 128;
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        delta.Dispose();
        return mask;
    }

    // Coverage 255 for x in [250,270) and 128 at x = 270, spanning the tile boundary at x = 256.
    private static MaskSurface CrossTileBand(SizeI size, TileStore store)
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        writer.GetTileSpan(new TileIndex(0, 0)).Clear();
        writer.GetTileSpan(new TileIndex(1, 0)).Clear();
        for (int y = 0; y < size.Height; y++)
        for (int x = 250; x <= 270; x++)
            writer.GetTileSpan(new TileIndex(x / T, 0))[y * T + (x % T)] =
                x == 270 ? (byte)128 : (byte)255;
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        delta.Dispose();
        return mask;
    }

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        DocumentSelection selection,
        params LayerNode[] layers
    ) => DocWith(engine, canvas, ColorDepth.Bpc8, selection, layers);

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        ColorDepth depth,
        DocumentSelection selection,
        params LayerNode[] layers
    )
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            depth,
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

    // Canvas coordinates in, straight layer-local BGRA out.
    private static (int B, int G, int R, int A) ReadPixel(Document doc, uint id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        int i = ((ly % T) * T + (lx % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static (int B, int G, int R, int A) ReadPixel16(Document doc, uint id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int i = ((ly % T) * T + (lx % T)) * 4;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    [Fact]
    public async Task Clear_ScalesAlphaByTheSelectionCoverage()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(engine, canvas, selection, UniformRaster(1, Blue, canvas, engine.Store));
        var before = doc.CurrentRevision.Selection.Active;

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.True(result.Succeeded);
        // Fully covered: transparent. The colour survives — the cut scales alpha only, as the source
        // cut of a floating move does.
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 7, 7));
        // Half covered (128): alpha × (255 − 128) / 255 = (200·127 + 127) / 255 = 100.
        Assert.Equal((255, 0, 0, 100), ReadPixel(doc, 1, 1, 0));
        // Inside the selection's bounds, outside its shape: untouched.
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 7, 0));
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 4, 2));

        // The hole stays selected: the clear rewrites pixels and nothing else.
        var after = doc.CurrentRevision.Selection.Active;
        Assert.True(after.IsActive);
        Assert.Same(before.Mask, after.Mask);
        Assert.Equal(before.Bounds, after.Bounds);
        Assert.Equal(before.Version, after.Version);
    }

    // The mask is canvas-sized while the layer's pixels are layer-local, so an implementation that
    // forgets the offset reads the staircase one shear over. Offsetting by (2,1) makes the correct
    // clear a STRICT SUBSET of the offset-blind one: every layer-local pixel on the diagonal is
    // cleared by the bug and retained by the correct read.
    [Fact]
    public async Task Clear_ReadsCoverageAtCanvasCoordinates_NotLayerLocal()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var offset = new PointI(2, 1);
        var doc = DocWith(
            engine,
            canvas,
            selection,
            UniformRaster(1, Blue, canvas, engine.Store, offset)
        );

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.True(result.Succeeded);
        // Layer-local (3,3) is canvas (5,4): off the staircase, so it survives. The offset-blind read
        // would see local (3,3) on the diagonal and clear it.
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 5, 4));
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 2, 1)); // local (0,0), canvas (2,1)
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 2, 4)); // local (0,3), canvas (2,4): covered
    }

    [Fact]
    public async Task Clear_WithNoSelection_ClearsTheWholeLayer()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            DocumentSelection.Empty,
            UniformRaster(1, Blue, canvas, engine.Store)
        );

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 7, 0));
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 7, 7));
    }

    [Fact]
    public async Task Clear_RefusesANonRasterOrUnknownLayer()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var group = new GroupLayer(Common(2), ImmutableArray<LayerNode>.Empty);
        var doc = DocWith(
            engine,
            canvas,
            selection,
            UniformRaster(1, Blue, canvas, engine.Store),
            group
        );

        var nonRaster = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(2)), null, Ct);
        var unknown = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(99)), null, Ct);

        Assert.False(nonRaster.Succeeded);
        Assert.Equal(nameof(LayerOperationError.RasterizeUnsupported), nonRaster.Failure!.Code);
        Assert.False(unknown.Succeeded);
        Assert.Equal(nameof(LayerOperationError.RasterizeUnsupported), unknown.Failure!.Code);
    }

    [Fact]
    public async Task Clear_RefusesAPixelLockedLayer_AndLeavesThePixels()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(
            engine,
            canvas,
            selection,
            UniformRaster(1, Blue, canvas, engine.Store, locks: LayerLocks.Pixels)
        );

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerLockedException), result.Failure!.Code);
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 0, 0)); // refused outright, not part-cleared
    }

    // Undo participation is structural — a plain DocumentCommand that records its pixel delta — but
    // structural is inference, so it is asserted. The half-covered pixel is the load-bearing one: an
    // undo that restored only the fully-cleared pixels would satisfy a coarser check.
    [Fact]
    public async Task Clear_IsUndone_RestoringEveryAlphaIncludingThePartialOne()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(engine, canvas, selection, UniformRaster(1, Blue, canvas, engine.Store));

        Assert.True(
            (await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct)).Succeeded
        );
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((255, 0, 0, 100), ReadPixel(doc, 1, 1, 0));

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 1, 0)); // 100 before the undo, not 0
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 7, 7));
    }

    // An 8x8 fixture lives inside tile (0,0), where a wrong in-tile index and an absolute one agree.
    // This band straddles the boundary at x = 256, so both the tile walk and the (lx % T, ly % T)
    // index have to be right.
    [Fact]
    public async Task Clear_SpansTheTileBoundary()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(320, 8);
        var mask = CrossTileBand(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(engine, canvas, selection, UniformRaster(1, Blue, canvas, engine.Store));

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 249, 0)); // just outside the band
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 250, 0));
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 255, 3)); // last column of tile (0,0)
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 256, 3)); // first column of tile (1,0)
        Assert.Equal((255, 0, 0, 0), ReadPixel(doc, 1, 269, 7));
        Assert.Equal((255, 0, 0, 100), ReadPixel(doc, 1, 270, 0)); // half covered, in tile (1,0)
        Assert.Equal((255, 0, 0, 200), ReadPixel(doc, 1, 271, 0));
    }

    // Coverage is byte-domain at every depth (doc 04), so a 16-bit alpha is scaled by the same 0..255
    // ratio. Reading a 16-bit surface as bytes, or scaling by 65535, gives a plausible-looking wrong
    // answer rather than a crash.
    [Fact]
    public async Task Clear_ScalesA16BitAlphaByTheSameByteCoverage()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var mask = Staircase(canvas, engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        const ulong blue16 = 65535ul | (40000ul << 48); // B = 65535, A = 40000
        var layer = new RasterLayer(
            Common(1),
            TileSurface.CreateUniform(canvas, TileFormat.Bgra16, blue16, engine.Store),
            default
        );
        var doc = DocWith(engine, canvas, ColorDepth.Bpc16, selection, layer);

        var result = await doc.ExecuteAsync(new ClearSelectionCommand(new LayerId(1)), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal((65535, 0, 0, 0), ReadPixel16(doc, 1, 0, 0));
        // (40000 · 127 + 127) / 255 = 19922, not 40000 · 127 / 65535 and not a byte-domain 100.
        Assert.Equal((65535, 0, 0, 19922), ReadPixel16(doc, 1, 1, 0));
        Assert.Equal((65535, 0, 0, 40000), ReadPixel16(doc, 1, 7, 0));
    }

    [Fact]
    public void ClearCanBeNamedCutInHistory()
    {
        Assert.Equal("Clear", new ClearSelectionCommand(new LayerId(1)).DisplayName);
        Assert.Equal("Cut", new ClearSelectionCommand(new LayerId(1), "Cut").DisplayName);
    }
}
