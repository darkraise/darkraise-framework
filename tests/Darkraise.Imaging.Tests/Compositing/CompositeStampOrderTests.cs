using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

// Fills one tile of the bottom layer with a byte value, marking exactly that tile dirty.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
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

public sealed class CompositeStampOrderTests
{
    private static readonly TileIndex K = new(0, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    // What the shared cache now serves for K must equal a composite of the current revision made by a
    // private compositor that has never cached anything.
    private static void AssertCacheServesTheCurrentPicture(EngineRuntime e, Document doc)
    {
        using var fresh = doc.PinForComposite();
        using var served = doc.Compositor.CompositeTile(fresh.Revision, fresh.Stamp, 0, K, Ct);
        using var truthCompositor = new Compositor(new LayerTreeCompositeProvider(), e.Store);
        using var truth = truthCompositor.CompositeTile(
            fresh.Revision,
            truthCompositor.TakeStamp(),
            0,
            K,
            Ct
        );
        Assert.True(
            served.Pixels.SequenceEqual(truth.Pixels),
            "the shared cache serves a picture of a superseded revision for the edited tile"
        );
    }

    // The gap a stale tile used to slip through: an edit publishes and invalidates between a render's
    // stamp and its pin. Read in that order, the render pins the NEW revision and is merely refused for its old
    // stamp. Read the other way round, it pins the OLD revision with the NEW stamp and caches it.
    [Fact]
    public async Task AnEditBetweenTheStampAndThePin_CannotLeaveTheOldPictureCached()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        doc.BetweenStampAndPinForTests = () =>
        {
            doc.BetweenStampAndPinForTests = null;
            doc.ExecuteAsync(new FillTileCommand(K, 0x11), ct: CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        };

        using (var pin = doc.PinForComposite())
        using (doc.Compositor.CompositeTile(pin.Revision, pin.Stamp, 0, K, Ct)) { }

        AssertCacheServesTheCurrentPicture(e, doc);
    }

    // A render that pinned the old revision before the edit, for a key nothing had cached yet.
    [Fact]
    public async Task ARenderOfTheOldRevision_IsRefusedForAKeyTheEditInvalidatedWhileAbsent()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);

        using (var pin = doc.PinForComposite()) // K has never been composited: absent from the cache
        {
            await doc.ExecuteAsync(new FillTileCommand(K, 0x22), ct: Ct);
            using (doc.Compositor.CompositeTile(pin.Revision, pin.Stamp, 0, K, Ct)) { }
        }

        AssertCacheServesTheCurrentPicture(e, doc);
    }

    // The viewport's renders are the concurrent path the ordering exists for, so they must take their
    // revision through PinForComposite, and the seam firing is the proof. There is no pixel check: the
    // seam's edit reschedules this viewport, which cancels the render before it composites anything.
    [Fact]
    public async Task ViewportRenders_TakeTheirRevisionThroughPinForComposite()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        bool seamRan = false;
        using var arrived = new ManualResetEventSlim(false);
        using var vp = doc.CreateViewport(
            new Darkraise.Imaging.Viewports.ViewportSpec(
                new RectD(0, 0, 512, 512),
                1.0,
                new SizeI(512, 512),
                Darkraise.Imaging.Viewports.MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += lease =>
        {
            lease.Dispose();
            arrived.Set();
        };
        doc.BetweenStampAndPinForTests = () =>
        {
            doc.BetweenStampAndPinForTests = null;
            seamRan = true;
            doc.ExecuteAsync(new FillTileCommand(K, 0x33), ct: CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        };

        vp.RequestFullFrame();
        Assert.True(arrived.Wait(TimeSpan.FromSeconds(30), Ct), "the viewport produced no frame");
        await Task.Delay(200, Ct); // let the render the edit scheduled finish before teardown

        Assert.True(
            seamRan,
            "RenderDirector pinned its revision without going through PinForComposite"
        );
    }
}
