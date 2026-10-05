using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

// A minimal paint command: copy-on-write a single tile and publish. Mirrors DocumentSpineTests'
// FillTileCommand but lives here so these lifecycle probes are self-contained.
file sealed class PaintTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Paint Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        ctx.EnsureUnlocked(node, LayerMutationKind.Pixels);
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

// Writes and completes a surface (recording the delta), then throws BEFORE publishing — exercising
// the failure path where the newly-written After tile has no owning revision and must still be freed.
file sealed class WriteThenThrowCommand(TileIndex tile) : DocumentCommand
{
    public override string DisplayName => "Write Then Throw";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(0x7A);
        w.Complete(out var delta);
        ctx.RecordDelta(delta);
        throw new InvalidLayerOperationException(
            LayerOperationError.MaskStateInvalid,
            "boom after write"
        );
    }
}

// C1/I1: every tile a command writes is Rent'd at refcount 1 (the writer's transient ref). After the
// adopting revision AddRefs it, that transient ref must be handed off (dropped) so the buffer frees
// when its last revision releases. These probes assert the engine tile pool's resident bytes return
// to baseline; each FAILS pre-fix with the leaked byte counts noted inline.
public sealed class SurfaceOwnershipHandoffTests
{
    private static readonly long OneTile = TileFormat.Bgra8.BytesPerTile; // 256*256*4 = 262144

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, SizeI size, BackgroundFill fill) =>
        e.Documents.CreateAsync(size, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, fill, Ct);

    [Fact] // (a) the whole-branch reviewer's exact probe: pre-fix ResidentBytes = 786432, expected 0.
    public async Task PaintThreeTiles_ThenClose_ReturnsResidentBytesToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes); // fresh engine

        var doc = await NewDoc(engine, new SizeI(1024, 1024), BackgroundFill.Transparent);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x10), ct: Ct);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(1, 0), 0x20), ct: Ct);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(2, 0), 0x30), ct: Ct);
        Assert.Equal(3 * OneTile, pool.ResidentBytes); // three live painted tiles

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // pre-fix: 786432 (three leaked writer refs)
    }

    [Fact] // (b) with the Stage-5 undo log, repainting a tile RETAINS the superseded version as the
    // undo pre-image (held by the next entry's bundle Before + the prior entry's anchor) instead of
    // freeing it while the doc is open; closing the document (which disposes history) frees everything.
    public async Task RepaintSameTile_RetainsSupersededVersionInHistory_FreesOnClose()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var doc = await NewDoc(engine, new SizeI(1024, 1024), BackgroundFill.Transparent);

        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x10), ct: Ct);
        Assert.Equal(OneTile, pool.ResidentBytes);

        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x20), ct: Ct);
        Assert.Equal(2 * OneTile, pool.ResidentBytes); // current version + retained undo pre-image
        Assert.Equal(2, doc.CurrentRevision.Id.Value); // document remains open and advanced

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // history disposal freed both versions
    }

    [Fact] // (c) a command that writes then fails must free its Afters and leave the doc usable.
    public async Task FailingCommandAfterWrites_RestoresBaseline_DocumentStaysFunctional()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var doc = await NewDoc(engine, new SizeI(512, 512), BackgroundFill.White);
        Assert.Equal(0, pool.ResidentBytes);

        var result = await doc.ExecuteAsync(new WriteThenThrowCommand(new TileIndex(0, 0)), ct: Ct);
        Assert.False(result.Succeeded);
        Assert.Equal(0, pool.ResidentBytes); // pre-fix: 262144 (leaked After of the failed write)

        var ok = await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x40), ct: Ct);
        Assert.True(ok.Succeeded); // gate released, doc still accepts commands
    }

    [Fact] // (d) MergeDown rasterizes a subtree via SubtreeRasterizer; its Afters must hand off too.
    public async Task MergeDown_ThenClose_ReturnsResidentBytesToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var doc = await NewDoc(engine, new SizeI(256, 256), BackgroundFill.White);
        Assert.Equal(0, pool.ResidentBytes);

        await doc.ExecuteAsync(
            new DuplicateLayersCommand(ImmutableArray.Create(new LayerId(1))),
            ct: Ct
        );
        var topId = doc.CurrentRevision.Root.Children[^1].Id; // duplicate sits above the background
        await doc.ExecuteAsync(new MergeDownCommand(topId), ct: Ct);

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // pre-fix: merged tile leaked
    }

    [Fact] // (e) ConvertDepth rematerializes every raster tile via DepthConvert; Afters must hand off.
    public async Task ConvertDepth_ThenClose_ReturnsResidentBytesToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var doc = await NewDoc(engine, new SizeI(256, 256), BackgroundFill.White);
        Assert.Equal(0, pool.ResidentBytes);

        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x40), ct: Ct);
        await doc.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc16), ct: Ct);

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // pre-fix: converted Bgra16 tile leaked
    }

    [Fact] // (a+I1) a composite read populates the compositor cache; close must drop it too.
    public async Task CompositeRead_ThenClose_ReturnsResidentBytesToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var doc = await NewDoc(engine, new SizeI(1024, 1024), BackgroundFill.Transparent);

        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 0x40), ct: Ct);
        using (
            var lease = doc.Composite.ReadCompositeRegion(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                new RectI(0, 0, 256, 256),
                ct: Ct
            )
        )
            Assert.Equal(256 * 256 * 4, lease.Pixels.Length);
        Assert.True(pool.ResidentBytes > OneTile); // painted tile + at least one cached composite tile

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // pre-fix: painted-tile leak + composite-cache leak
    }
}
