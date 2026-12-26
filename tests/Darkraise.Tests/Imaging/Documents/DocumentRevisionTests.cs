using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class DocumentRevisionTests
{
    // Interim WithRasterContent bridge is gone (Task 18) — reach the surface via the tree directly.
    private static TileSurface SurfaceOf(DocumentRevision rev) => ((RasterLayer)rev.Root.Children[0]).Surface;

    private static RasterLayer Raster(TileSurface surface) =>
        new(
            new LayerCommon(
                new LayerId(1),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            surface,
            new PointI(0, 0)
        );

    // Builds the next revision by swapping the single background raster's surface, mirroring what the
    // command spine does via ctx.With — the interim WithRasterContent bridge is gone.
    private static DocumentRevision NextRev(DocumentRevision rev, RevisionChain chain, TileSurface content)
    {
        var node = (RasterLayer)rev.Root.Children[0];
        var root = TreeOps.Replace(rev.Root, node.Id, node.WithSurface(content, node.Offset));
        return new DocumentRevision(
            chain.NextId(),
            rev.CanvasSize,
            rev.Ppi,
            rev.Depth,
            rev.ColorType,
            rev.Profile,
            root,
            rev.AlphaChannels,
            rev.Guides,
            rev.Metadata,
            rev.Selection,
            rev.Develop,
            chain.NextContentVersion()
        );
    }

    private static (TileStore, DocumentRevision) Rev0(int px)
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var content = TileSurface.CreateUniform(new SizeI(px, px), TileFormat.Bgra8, 0ul, store);
        var root = GroupLayer.NewRoot(new SizeI(px, px)).WithChildren(ImmutableArray.Create<LayerNode>(Raster(content)));
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(px, px),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        return (store, rev);
    }

    [Fact]
    public void Publish_SharesUntouchedTiles_PreImageSurvivesUnderCow()
    {
        var (store, rev0) = Rev0(512);
        var chain = new RevisionChain(rev0);
        using var writer = new SurfaceWriter(SurfaceOf(rev0), store);
        writer.GetTileSpan(new TileIndex(0, 0)).Fill(0xAA);
        var content1 = writer.Complete(out var delta);
        var rev1 = NextRev(rev0, chain, content1);
        var pinned0 = chain.Pin(); // reader pins revision 0 before publish
        chain.Publish(rev1);
        using (var oldLease = SurfaceOf(pinned0).ReadTile(new TileIndex(0, 0)))
            Assert.True(SurfaceOf(pinned0).TryGetUniform(new TileIndex(0, 0), out _)); // rev0 unchanged (uniform)
        using (var newLease = SurfaceOf(rev1).ReadTile(new TileIndex(0, 0)))
            Assert.Equal(0xAA, newLease.Pixels[0]);
        pinned0.Release();
        delta.Dispose();
    }

    [Fact]
    public void DuplicateContent_SharesSurfaceReference_ClonesNothing()
    {
        var (store, rev0) = Rev0(4096);
        var chain = new RevisionChain(rev0);
        // A layer/content duplicate shares the same immutable TileSurface reference (FR-ENG-01).
        var rev1 = NextRev(rev0, chain, SurfaceOf(rev0));
        chain.Publish(rev1);
        Assert.Equal(0, store.Diagnostics.TileBuffersCloned);
    }

    [Fact]
    public void Pin_KeepsContentAlive_ReleaseAtZeroFrees()
    {
        var (store, rev0) = Rev0(512);
        var chain = new RevisionChain(rev0);
        var pinned = chain.Pin();
        Assert.True(pinned.RefCount >= 2); // publishing reference + this pin
        pinned.Release();
        Assert.True(chain.Current.RefCount >= 1);
    }

    [Fact]
    public void Pin_OfAClosedChain_Throws_EvenWhileSomethingElseHoldsTheRevision()
    {
        var (_, rev0) = Rev0(512);
        var chain = new RevisionChain(rev0);
        var held = chain.Pin();
        chain.Close();
        Assert.Equal(1, held.RefCount);

        Assert.Throws<ObjectDisposedException>(() => chain.Pin());

        held.Release();
        Assert.Throws<ObjectDisposedException>(() => chain.Pin());
    }

    // Raw Threads (not Tasks) drive a real writer-vs-readers race against Pin/Publish, so xUnit1031
    // (blocking task operations) does not apply here — Thread.Join is not a Task op — but the analyzer
    // still flags the manual Thread usage pattern; suppressed for the same reason as WorkerPoolTests.
#pragma warning disable xUnit1031
    [Fact]
    public void ConcurrentPinAndPublish_NoResurrectionDoubleFree()
    {
        var (store, rev0) = Rev0(512);
        var chain = new RevisionChain(rev0);
        bool stop = false;
        Exception? failure = null;

        var writer = new Thread(() =>
        {
            try
            {
                while (!Volatile.Read(ref stop))
                {
                    using var w = new SurfaceWriter(SurfaceOf(chain.Current), store);
                    w.GetTileSpan(new TileIndex(0, 0)).Fill(0xAB); // real buffer -> ReleaseAll not a no-op
                    var content = w.Complete(out var d);
                    var next = NextRev(rev0, chain, content);
                    chain.Publish(next);
                    d.Dispose();
                }
            }
            catch (Exception ex)
            {
                Volatile.Write(ref failure, ex);
                Volatile.Write(ref stop, true);
            }
        });

        var readers = Enumerable
            .Range(0, 4)
            .Select(_ => new Thread(() =>
            {
                try
                {
                    while (!Volatile.Read(ref stop))
                    {
                        var pinned = chain.Pin();
                        pinned.Release();
                    }
                }
                catch (Exception ex)
                {
                    Volatile.Write(ref failure, ex);
                    Volatile.Write(ref stop, true);
                }
            }))
            .ToArray();

        writer.Start();
        foreach (var r in readers)
            r.Start();
        Thread.Sleep(TimeSpan.FromMilliseconds(500)); // let them race
        Volatile.Write(ref stop, true);
        writer.Join();
        foreach (var r in readers)
            r.Join();

        Assert.Null(failure); // no Dead-handle crash / corruption under concurrent Pin vs Publish
    }
#pragma warning restore xUnit1031
}
