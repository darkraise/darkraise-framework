using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

// FR-INT-01, engine half: PasteLayerCommand turns an already-decoded clipboard surface into a new
// raster layer. Every canvas/source pair below is non-square and asymmetric in both axes, so a centred
// offset cannot agree with a top-left placement by coincidence. A paste larger than the canvas keeps
// every pixel -- RasterLayer.Offset permits pixels beyond the canvas (FR-DOC-02) -- so the oversized
// fixture asserts the offset goes negative and the surface is untouched, not that content was
// discarded. A source whose depth does not match the document's must be converted before it becomes a
// RasterLayer (doc's own ProfileCommands.cs already records the crash/garbage cost of skipping this).
public sealed class PasteLayerCommandTests
{
    private const int T = TileFormat.TileSize;
    private static readonly long Bgra8TileBytes = TileFormat.Bgra8.BytesPerTile;
    private static readonly long Bgra16TileBytes = TileFormat.Bgra16.BytesPerTile;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon FillerCommon(uint id) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            id
        );

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        DocumentSelection selection
    ) => DocWith(engine, canvas, selection, ImmutableArray<LayerNode>.Empty);

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        DocumentSelection selection,
        ImmutableArray<LayerNode> layers
    ) => DocWith(engine, canvas, ColorDepth.Bpc8, selection, layers);

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        ColorDepth depth,
        DocumentSelection selection
    ) => DocWith(engine, canvas, depth, selection, ImmutableArray<LayerNode>.Empty);

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        ColorDepth depth,
        DocumentSelection selection,
        ImmutableArray<LayerNode> layers
    )
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(layers);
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

    // A document registered with the runtime's own DocumentManager, needed only where a test must
    // release the document through engine.Documents.CloseAsync (the ownership tests) -- a hand-built
    // Document via DocWith is never in that registry.
    private static Task<Document> NewManagedDocAsync(
        EngineRuntime engine,
        SizeI canvas,
        ColorDepth depth
    ) =>
        engine.Documents.CreateAsync(
            canvas,
            72.0,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

    private static TileSurface Uniform(EngineRuntime engine, SizeI size) =>
        TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, engine.Store);

    // Writes named 8-bit BGRA marker pixels over a transparent base, all inside tile (0,0) -- every
    // fixture here is far smaller than one 256x256 tile.
    private static TileSurface Marked(
        EngineRuntime engine,
        SizeI size,
        params (int X, int Y, byte B, byte G, byte R, byte A)[] marks
    )
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, engine.Store);
        using var writer = new SurfaceWriter(baseSurface, engine.Store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        foreach (var (x, y, b, g, r, a) in marks)
        {
            int i = (y * T + x) * 4;
            span[i] = b;
            span[i + 1] = g;
            span[i + 2] = r;
            span[i + 3] = a;
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    // 16-bit counterpart of Marked, for the "foreign depth" fixtures.
    private static TileSurface Marked16(
        EngineRuntime engine,
        SizeI size,
        params (int X, int Y, ushort B, ushort G, ushort R, ushort A)[] marks
    )
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Bgra16, 0ul, engine.Store);
        using var writer = new SurfaceWriter(baseSurface, engine.Store);
        var span = MemoryMarshal.Cast<byte, ushort>(writer.GetTileSpan(new TileIndex(0, 0)));
        foreach (var (x, y, b, g, r, a) in marks)
        {
            int i = (y * T + x) * 4;
            span[i] = b;
            span[i + 1] = g;
            span[i + 2] = r;
            span[i + 3] = a;
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    private static (int B, int G, int R, int A) ReadPixel(RasterLayer layer, int x, int y)
    {
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        int i = ((ly % T) * T + (lx % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static (int B, int G, int R, int A) ReadPixel16(RasterLayer layer, int x, int y)
    {
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int i = ((ly % T) * T + (lx % T)) * 4;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static RasterLayer PastedLayer(Document doc, PasteLayerCommand command)
    {
        Assert.True(command.PastedLayerId.HasValue);
        return Assert.IsType<RasterLayer>(
            doc.CurrentRevision.FindLayer(command.PastedLayerId!.Value)
        );
    }

    // ── Centring ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Paste_SmallerThanCanvas_CentresItAndAdoptsTheSurfaceUnchanged()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(40, 30);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty);
        var source = Uniform(engine, new SizeI(10, 6));

        var command = new PasteLayerCommand(source, "Pasted Layer");
        var result = await doc.ExecuteAsync(command, null, Ct);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Warnings);
        var layer = PastedLayer(doc, command);
        Assert.Same(source, layer.Surface); // adopted, never resampled/copied when it already fits
        // (40-10)/2 = 15, (30-6)/2 = 12 -- an axis swap or a top-left placement both land elsewhere.
        Assert.Equal(new PointI(15, 12), layer.Offset);
        Assert.Same(doc.CurrentRevision.Root.Children[^1], layer); // inserted above the top
        Assert.Equal("Pasted Layer", layer.Name);
    }

    // R1: a paste larger than the canvas keeps every pixel via a negative offset rather than cropping.
    // 31x9 into a 20x16 canvas is deliberately a MIXED-axis case -- wider than the canvas (overhangs
    // both sides) but shorter (fits, ordinary positive centring) -- and both axis deltas (20-31=-11,
    // 16-9=7) are ODD, so the "extra pixel favors bottom/right" truncating-division convention is
    // pinned on both axes in one fixture.
    [Fact]
    public async Task Paste_LargerThanCanvas_KeepsEveryPixelWithANegativeOffset_AndReports()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var doc = DocWith(engine, canvas, DocumentSelection.Empty);
        var source = Marked(
            engine,
            new SizeI(31, 9),
            (0, 0, 10, 20, 30, 255), // source's own top-left corner
            (30, 8, 1, 2, 3, 255) // source's own bottom-right corner
        );

        var command = new PasteLayerCommand(source, "Pasted Layer");
        var result = await doc.ExecuteAsync(command, null, Ct);

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, w => w.Code == "PasteExtendsBeyondCanvas");
        var layer = PastedLayer(doc, command);
        Assert.Same(source, layer.Surface); // every pixel kept -- no crop, no copy
        // (20-31)/2 = -5 (favors the right edge with the extra overhang pixel: 5 left, 6 right);
        // (16-9)/2 = 3 (ordinary positive centring, favors the bottom with 4 vs 3).
        Assert.Equal(new PointI(-5, 3), layer.Offset);

        // Canvas coordinates of the source's own two corners, read back through the negative offset.
        Assert.Equal((10, 20, 30, 255), ReadPixel(layer, -5, 3));
        Assert.Equal((1, 2, 3, 255), ReadPixel(layer, 25, 11));
    }

    // ── Depth conversion (C1) ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Paste_EightBitSource_IntoASixteenBitDocument_ConvertsBeforeAdopting()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var doc = DocWith(engine, canvas, ColorDepth.Bpc16, DocumentSelection.Empty);
        var source = Marked(engine, new SizeI(8, 6), (0, 0, 40, 80, 120, 255));

        var command = new PasteLayerCommand(source, "Pasted Layer");
        var result = await doc.ExecuteAsync(command, null, Ct);

        Assert.True(result.Succeeded);
        var layer = PastedLayer(doc, command);
        Assert.Equal(TileFormat.Bgra16, layer.Surface.Format); // matches the document's own depth
        Assert.NotSame(source, layer.Surface); // a real conversion, not the 8-bit source reinterpreted
        // DepthMath.Expand8To16 is exact: v*257. A naive v<<8 would give 10240/20480/30720/65280 instead.
        Assert.Equal(
            (10280, 20560, 30840, 65535),
            ReadPixel16(layer, layer.Offset.X, layer.Offset.Y)
        );
    }

    [Fact]
    public async Task Paste_SixteenBitSource_IntoAnEightBitDocument_ConvertsBeforeAdopting()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var doc = DocWith(engine, canvas, ColorDepth.Bpc8, DocumentSelection.Empty);
        var source = Marked16(engine, new SizeI(8, 6), (0, 0, 60000, 40000, 20000, 65535));

        var command = new PasteLayerCommand(source, "Pasted Layer");
        var result = await doc.ExecuteAsync(command, null, Ct);

        Assert.True(result.Succeeded);
        var layer = PastedLayer(doc, command);
        Assert.Equal(TileFormat.Bgra8, layer.Surface.Format); // matches the document's own depth
        Assert.NotSame(source, layer.Surface);
        // DepthMath.Reduce16To8 is round-nearest: (v*255+32767)/65535. 60000 -> 233, which a naive
        // v>>8 (234) would miss; 40000 -> 156; 20000 -> 78; 65535 -> 255 exactly.
        Assert.Equal((233, 156, 78, 255), ReadPixel(layer, layer.Offset.X, layer.Offset.Y));
    }

    // ── Selection (I1): only the active selection is the plan's concern ─────────────────────────────

    [Fact]
    public async Task Paste_MakesTheNewLayerFindable_AndClearsTheActiveSelection()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var mask = MaskSurface.FromSurface(
            TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 255ul, engine.Store)
        );
        var selectionBefore = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(engine, canvas, selectionBefore);
        Assert.True(doc.CurrentRevision.Selection.Active.IsActive); // sanity: the fixture starts selected
        var source = Uniform(engine, new SizeI(8, 6));

        var command = new PasteLayerCommand(source, "Pasted Layer");
        var result = await doc.ExecuteAsync(command, null, Ct);

        Assert.True(result.Succeeded);
        var layer = PastedLayer(doc, command); // the exposed id resolves to the real inserted layer
        Assert.Same(doc.CurrentRevision.Root.Children[^1], layer);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
    }

    // I1 regression: DocumentSelection.Empty clears Stored and QuickMask too, which the plan never
    // asked for -- every sibling clearing command (DeselectCommand excepted, since ITS whole point is
    // remembering what was deselected) preserves both. A set QuickMask is the discriminating value: a
    // wrong fix that substitutes DocumentSelection.Empty would produce null here.
    [Fact]
    public async Task Paste_ClearsOnlyTheActiveSelection_PreservingStoredAndQuickMask()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var activeMask = MaskSurface.FromSurface(
            TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 255ul, engine.Store)
        );
        var storedMask = MaskSurface.FromSurface(
            TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 128ul, engine.Store)
        );
        var quickMask = new QuickMaskState(
            MaskSurface.FromSurface(
                TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 64ul, engine.Store)
            ),
            new ColorRgba(255, 0, 0, 255),
            0.5f
        );
        var selectionBefore = new DocumentSelection(
            SelectionState.FromMask(activeMask, 1),
            storedMask,
            quickMask
        );
        var doc = DocWith(engine, canvas, selectionBefore);
        var source = Uniform(engine, new SizeI(8, 6));

        var result = await doc.ExecuteAsync(
            new PasteLayerCommand(source, "Pasted Layer"),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        var selectionAfter = doc.CurrentRevision.Selection;
        Assert.False(selectionAfter.Active.IsActive); // still cleared, per the plan's decision
        Assert.Same(storedMask, selectionAfter.Stored); // NOT clobbered by the paste
        Assert.Same(quickMask, selectionAfter.QuickMask); // NOT reset by the paste
    }

    // ── Document limits ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Paste_ExceedingMaxLayers_RaisesDocumentLimitException_AndInsertsNothing()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        // Root (1) + (MaxLayers - 1) childless filler groups = exactly MaxLayers nodes already.
        var fillers = ImmutableArray.CreateRange(
            Enumerable
                .Range(1, DocumentLimits.MaxLayers - 1)
                .Select(i =>
                    (LayerNode)
                        new GroupLayer(FillerCommon((uint)i), ImmutableArray<LayerNode>.Empty)
                )
        );
        var doc = DocWith(engine, canvas, DocumentSelection.Empty, fillers);
        Assert.Equal(DocumentLimits.MaxLayers, doc.CurrentRevision.NodeCount);
        var source = Uniform(engine, new SizeI(8, 6));

        var result = await doc.ExecuteAsync(
            new PasteLayerCommand(source, "Pasted Layer"),
            null,
            Ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(DocumentLimitException), result.Failure!.Code);
        Assert.Equal(DocumentLimits.MaxLayers, doc.CurrentRevision.NodeCount); // unchanged
    }

    // ── Undo ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Paste_Undo_RemovesTheLayerAndRestoresTheSelection()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(20, 16);
        var mask = MaskSurface.FromSurface(
            TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 255ul, engine.Store)
        );
        var selectionBefore = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var doc = DocWith(engine, canvas, selectionBefore);
        var source = Uniform(engine, new SizeI(8, 6));

        var result = await doc.ExecuteAsync(
            new PasteLayerCommand(source, "Pasted Layer"),
            null,
            Ct
        );
        Assert.True(result.Succeeded);
        Assert.Single(doc.CurrentRevision.Root.Children);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);

        var undone = await doc.History.UndoAsync(Ct);

        Assert.True(undone.Succeeded);
        Assert.Empty(doc.CurrentRevision.Root.Children);
        Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
    }

    // ── Ownership (I2): strictly more surface here than Place -- a second With call, and (when the
    // depth differs) a second allocated surface. Modelled on
    // PlaceLayerCommandTests.LoadPlaceDisposeThenClose_ReturnsThePoolToBaseline. ─────────────────────

    [Fact]
    public async Task Paste_SameDepth_AdoptsWithoutExtraAllocation_AndReleasesCleanlyOnClose()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var canvas = new SizeI(20, 16);
        var doc = await NewManagedDocAsync(engine, canvas, ColorDepth.Bpc8);
        Assert.Equal(0, pool.ResidentBytes); // a transparent background allocates no tile buffers

        var source = Marked(engine, new SizeI(8, 6), (0, 0, 1, 2, 3, 255));
        Assert.Equal(Bgra8TileBytes, pool.ResidentBytes);

        using var decoded = new ClipboardDecodeResult(source, ImmutableArray<string>.Empty, true);
        var result = await doc.ExecuteAsync(
            new PasteLayerCommand(source, "Pasted Layer"),
            null,
            Ct
        );
        Assert.True(result.Succeeded);

        decoded.Dispose(); // the caller's single required release
        Assert.Equal(Bgra8TileBytes, pool.ResidentBytes); // unchanged: the document is now sole owner

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task Paste_ForeignDepth_AllocatesOneConvertedSurface_AndReleasesCleanlyOnClose()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var canvas = new SizeI(20, 16);
        var doc = await NewManagedDocAsync(engine, canvas, ColorDepth.Bpc16); // document is 16-bit
        Assert.Equal(0, pool.ResidentBytes);

        var source = Marked(engine, new SizeI(8, 6), (0, 0, 1, 2, 3, 255)); // 8-bit source
        Assert.Equal(Bgra8TileBytes, pool.ResidentBytes);

        using var decoded = new ClipboardDecodeResult(source, ImmutableArray<string>.Empty, true);
        var result = await doc.ExecuteAsync(
            new PasteLayerCommand(source, "Pasted Layer"),
            null,
            Ct
        );
        Assert.True(result.Succeeded);
        // The original 8-bit tile and the freshly converted 16-bit tile are BOTH resident at once: the
        // conversion is a genuine second allocation, not an in-place reinterpretation of the source.
        Assert.Equal(Bgra8TileBytes + Bgra16TileBytes, pool.ResidentBytes);

        decoded.Dispose(); // drops the ORIGINAL 8-bit surface's only reference -- never adopted
        Assert.Equal(Bgra16TileBytes, pool.ResidentBytes); // only the converted, document-owned surface remains

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── Constructor contract ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void Construct_WithNoSourceOrNoName_IsRejectedAtTheCallSite()
    {
        var surface = TileSurface.CreateUniform(new SizeI(4, 4), TileFormat.Bgra8, 0ul);
        Assert.Throws<ArgumentNullException>(() => new PasteLayerCommand(null!, "x"));
        Assert.Throws<ArgumentException>(() => new PasteLayerCommand(surface, ""));
    }
}
