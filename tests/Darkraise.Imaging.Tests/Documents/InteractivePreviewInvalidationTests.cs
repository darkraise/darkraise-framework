using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

// Every interactive preview rebuilds from the pinned session baseline, but the composite cache is keyed
// on (level, tile) with no revision in it (CompositeCache). So a preview that invalidates only its OWN
// footprint leaves the previous preview's pixels cached wherever that preview reached and this one does
// not — a drag out and back leaves the sprite behind in the band it vacated. These pin that the engine
// invalidates the previous footprint as well as the current one, on the preview path AND on commit.
public sealed class InteractivePreviewInvalidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly SizeI Canvas = new(1024, 256);
    private const int Sprite = 256;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    // One opaque red square at the origin on an otherwise empty (transparent) canvas, so any pixel the
    // square does not currently cover must composite to transparent black.
    private static Document DocWithSprite(EngineRuntime engine)
    {
        var layer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "L1",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                1
            ),
            TileSurface.CreateUniform(
                new SizeI(Sprite, Sprite),
                TileFormat.Bgra8,
                0xFF_FF_00_00ul, // BGRA packed: opaque red
                engine.Store
            ),
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(Canvas).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        return new Document(
            engine,
            DocumentId.New(),
            new DocumentRevision(
                new RevisionId(0),
                Canvas,
                72.0,
                ColorDepth.Bpc8,
                DocumentColorType.Rgb,
                ColorProfileId.SRgb,
                root,
                ImmutableArray<AlphaChannel>.Empty,
                ImmutableArray<Guide>.Empty,
                DocumentMetadata.Empty,
                DocumentSelection.Empty,
                null,
                0
            )
        );
    }

    // Resolves when the next Changed lands. A preview is published on the writer lane and the event is
    // raised there, so awaiting one step at a time is what keeps the latest-wins mailbox from coalescing
    // the two drag positions this test depends on being distinct.
    private static Task NextChange(Document doc)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? sender, DocumentChangedEventArgs e)
        {
            doc.Changed -= Handler;
            tcs.TrySetResult();
        }
        doc.Changed += Handler;
        return tcs.Task;
    }

    private static (int B, int G, int R, int A) CompositePixel(Document doc, int x, int y)
    {
        using var lease = doc.Compositor.CompositeTile(
            doc.CurrentRevision,
            doc.Compositor.TakeStamp(),
            0,
            new TileIndex(x >> 8, y >> 8),
            Ct
        );
        int i = (((y & 255) * 256) + (x & 255)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static void CompositeWholeCanvas(Document doc)
    {
        foreach (var tile in TileMath.TilesCovering(new RectI(0, 0, Canvas.Width, Canvas.Height)))
            doc.Compositor.CompositeTile(
                    doc.CurrentRevision,
                    doc.Compositor.TakeStamp(),
                    0,
                    tile,
                    Ct
                )
                .Dispose();
    }

    [Fact]
    public async Task DraggingOutThenBack_LeavesNoGhostInTheVacatedBand()
    {
        await using var engine = NewEngine();
        var doc = DocWithSprite(engine);
        _ = doc.Compositor; // materialize before the gesture: a null cache cannot be invalidated

        using var session = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] });

        var first = NextChange(doc);
        session.Update(InteractiveInput.MoveDelta(new PointI(512, 0)));
        await first;
        // The frame a person would see at this drag position: it caches the sprite into tile (2,0).
        CompositeWholeCanvas(doc);
        Assert.Equal((0, 0, 255, 255), CompositePixel(doc, 640, 128));

        var second = NextChange(doc);
        session.Update(InteractiveInput.MoveDelta(new PointI(256, 0)));
        await second;

        // The sprite now spans canvas x 256..512, so the band 512..768 it vacated must be transparent.
        Assert.Equal(
            new PointI(256, 0),
            ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset
        );
        Assert.Equal((0, 0, 0, 0), CompositePixel(doc, 640, 128));
    }

    // Returning a layer to its exact starting point is a documented no-op: the command hands back its
    // own input revision, marks nothing, and publishes nothing. The previews that got there are still
    // cached, so the carry is the only thing that repaints them.
    [Fact]
    public async Task DraggingOutThenBackToTheStart_LeavesNoGhost_EvenThoughNothingIsCommitted()
    {
        await using var engine = NewEngine();
        var doc = DocWithSprite(engine);
        _ = doc.Compositor;

        using (var session = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] }))
        {
            var first = NextChange(doc);
            session.Update(InteractiveInput.MoveDelta(new PointI(512, 0)));
            await first;
            CompositeWholeCanvas(doc);
            Assert.Equal((0, 0, 255, 255), CompositePixel(doc, 640, 128));

            var second = NextChange(doc);
            session.Update(InteractiveInput.MoveDelta(new PointI(0, 0)));
            await second;

            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(
            new PointI(0, 0),
            ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset
        );
        Assert.Equal((0, 0, 0, 0), CompositePixel(doc, 640, 128));
    }

    [Fact]
    public async Task CommittingAfterDraggingBack_LeavesNoGhostInTheVacatedBand()
    {
        await using var engine = NewEngine();
        var doc = DocWithSprite(engine);
        _ = doc.Compositor;

        using (var session = doc.BeginMove(new MoveDescriptor { Targets = [new LayerId(1)] }))
        {
            var first = NextChange(doc);
            session.Update(InteractiveInput.MoveDelta(new PointI(512, 0)));
            await first;
            CompositeWholeCanvas(doc);

            var second = NextChange(doc);
            session.Update(InteractiveInput.MoveDelta(new PointI(256, 0)));
            await second;

            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }

        // Commit marks only the final delta's footprint, so a band dirtied by an earlier preview is never
        // re-marked by the commit itself: without the preview carry the ghost outlives the gesture and
        // survives until an unrelated edit or a cache eviction happens to cover it.
        Assert.Equal(
            new PointI(256, 0),
            ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Offset
        );
        Assert.Equal((0, 0, 0, 0), CompositePixel(doc, 640, 128));
    }
}
