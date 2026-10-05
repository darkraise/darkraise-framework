using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class CompositeCacheStampTests
{
    private static readonly CompositeKey Dirty = new(0, new TileIndex(0, 0));
    private static readonly CompositeKey Clean = new(0, new TileIndex(1, 0));

    private static TileStore NewStore() => TileStore.CreateForTests(1L * 1024 * 1024 * 1024);

    private static int Rent(TileStore store) => store.Pool.Rent(TileFormat.Bgra8).Handle;

    private static void Release(TileStore store, int handle) =>
        store.Pool.Release(TileRef.Buffer(handle));

    // An overlapping invalidate refuses only the keys it dropped. Against one global generation, the
    // clean key below would be refused too, which is the doubling of composite work v0.24 measured.
    [Fact]
    public void CleanKeys_StillCache_WhenAnOverlappingInvalidateDroppedOthers()
    {
        var store = NewStore();
        var cache = new CompositeCache();
        int stamp = cache.Generation;

        cache.InvalidateKeys([Dirty], store.Pool);

        int clean = Rent(store);
        Assert.Equal(
            CompositeInsert.Inserted,
            cache.TryInsertOrAcquire(Clean, clean, stamp, store.Pool, out _)
        );
        int dirty = Rent(store);
        Assert.Equal(
            CompositeInsert.Superseded,
            cache.TryInsertOrAcquire(Dirty, dirty, stamp, store.Pool, out _)
        );

        Release(store, clean);
        Release(store, dirty);
        cache.DropAll(store.Pool);
    }

    // The common case is an ABSENT key: an invalidate dropped it and nothing re-cached it yet. A render
    // stamped before that invalidate must still be refused for it.
    [Fact]
    public void AnAbsentKey_StillRefusesAStampOlderThanItsInvalidate()
    {
        var store = NewStore();
        var cache = new CompositeCache();
        int stamp = cache.Generation;

        cache.InvalidateKeys([Dirty], store.Pool); // nothing was cached under Dirty

        int candidate = Rent(store);
        Assert.Equal(
            CompositeInsert.Superseded,
            cache.TryInsertOrAcquire(Dirty, candidate, stamp, store.Pool, out _)
        );
        Release(store, candidate);
    }

    [Fact]
    public void AStampTakenAfterTheInvalidate_IsAccepted()
    {
        var store = NewStore();
        var cache = new CompositeCache();
        cache.InvalidateKeys([Dirty], store.Pool);
        int stamp = cache.Generation;

        int candidate = Rent(store);
        Assert.Equal(
            CompositeInsert.Inserted,
            cache.TryInsertOrAcquire(Dirty, candidate, stamp, store.Pool, out _)
        );
        Release(store, candidate);
        cache.DropAll(store.Pool);
    }

    // A key's drop stamp refuses only renders older than that drop. An invalidate of some other key moves
    // the generation on without making this render stale, so against the global generation a key once
    // edited would never cache again.
    [Fact]
    public void ADroppedKey_CachesAgain_AfterAnotherKeyIsInvalidated()
    {
        var store = NewStore();
        var cache = new CompositeCache();
        cache.InvalidateKeys([Dirty], store.Pool);
        int stamp = cache.Generation;

        cache.InvalidateKeys([Clean], store.Pool);

        int candidate = Rent(store);
        Assert.Equal(
            CompositeInsert.Inserted,
            cache.TryInsertOrAcquire(Dirty, candidate, stamp, store.Pool, out _)
        );
        Release(store, candidate);
        cache.DropAll(store.Pool);
    }

    [Fact]
    public void InvalidateAll_RefusesEveryOlderStamp_AndAcceptsANewOne()
    {
        var store = NewStore();
        var cache = new CompositeCache();
        int before = cache.Generation;

        cache.InvalidateAll(store.Pool);

        int old = Rent(store);
        Assert.Equal(
            CompositeInsert.Superseded,
            cache.TryInsertOrAcquire(Clean, old, before, store.Pool, out _)
        );
        int fresh = Rent(store);
        Assert.Equal(
            CompositeInsert.Inserted,
            cache.TryInsertOrAcquire(Clean, fresh, cache.Generation, store.Pool, out _)
        );
        Release(store, old);
        Release(store, fresh);
        cache.DropAll(store.Pool);
    }

    [Fact]
    public void ACacheHit_IsCounted()
    {
        var (store, rev) = Setup(256);
        using var provider = new PerTileProvider();
        using var comp = new Compositor(provider, store);
        var ct = TestContext.Current.CancellationToken;
        long before = store.Diagnostics.CompositeCacheHits;

        using (comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct)) { }
        using (comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct)) { }

        Assert.Equal(before + 1, store.Diagnostics.CompositeCacheHits);
    }

    // A composite refused by the cache is still work done; the refusals are what an over-broad
    // invalidate costs, so they are counted.
    [Fact]
    public void ARefusedComposite_IsCounted()
    {
        var (store, rev) = Setup(512);
        using var provider = new InvalidateOnRender();
        using var comp = new Compositor(provider, store);
        provider.Target = comp;
        long before = store.Diagnostics.CompositesRefused;

        using (
            comp.CompositeTile(
                rev,
                comp.TakeStamp(),
                0,
                new TileIndex(0, 0),
                TestContext.Current.CancellationToken
            )
        ) { }

        Assert.Equal(before + 1, store.Diagnostics.CompositesRefused);
    }

    // The interleaving an invalidate split into a bump and separately-locked drops allows: a render
    // stamped AFTER the bump recurses into a level-1 parent, hits a level-0 child the drop loop has not
    // reached yet, and caches a parent built from the superseded picture under a current stamp. Nothing
    // invalidates it again. The provider parks the render inside another child so the test can let the
    // invalidate finish in between, deterministically rather than by timing.
    [Fact]
    public async Task APyramidParent_IsNeverBuiltFromAChildTheSameInvalidateIsAboutToDrop()
    {
        var (store, rev) = Setup(512);
        using var provider = new PerTileProvider { FillAt00 = 0xA0 };
        using var comp = new Compositor(provider, store);
        var ct = TestContext.Current.CancellationToken;

        // Only child (0,0) is cached, at the old colour; the parent and the other children are not.
        using (comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct)) { }

        provider.FillAt00 = 0xB0; // the edit changes tile (0,0) and nothing else
        provider.Release.Reset(); // the render below parks inside child (1,1)
        Task? render = null;
        comp.CacheForTests.InsideInvalidateForTests = () =>
        {
            comp.CacheForTests.InsideInvalidateForTests = null;
            render = Task.Run(
                () =>
                {
                    using var _ = comp.CompositeTile(
                        rev,
                        comp.TakeStamp(),
                        1,
                        new TileIndex(0, 0),
                        CancellationToken.None
                    );
                },
                ct
            );
            // Split invalidate: the render hits the stale child and parks in (1,1) before any drop.
            // Atomic invalidate: the render waits on the cache gate instead, and this times out.
            provider.Reached.Wait(TimeSpan.FromSeconds(1), ct);
        };

        comp.Invalidate([new TileIndex(0, 0)]);
        provider.Release.Set();
        await render!.WaitAsync(TimeSpan.FromSeconds(30), ct);

        using var parent = comp.CompositeTile(rev, comp.TakeStamp(), 1, new TileIndex(0, 0), ct);
        Assert.Equal(0xB0, parent.Pixels[0]); // the parent's (0,0) quadrant comes from the NEW child
    }

    private static (TileStore, DocumentRevision) Setup(int px)
    {
        var store = NewStore();
        var content = TileSurface.CreateUniform(
            new SizeI(px, px),
            TileFormat.Bgra8,
            0xFF202020ul,
            store
        );
        var layer = new RasterLayer(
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
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer
            .NewRoot(new SizeI(px, px))
            .WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(px, px),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        return (store, rev);
    }

    // Invalidates the tile it is rendering, once, so the render's own insert is refused.
    private sealed class InvalidateOnRender : ICompositeProvider, IDisposable
    {
        public Compositor? Target { get; set; }

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst)
        {
            if (Target is { } compositor)
            {
                Target = null;
                compositor.Invalidate([tile]);
            }
            dst.Fill(0x40);
            return true;
        }

        public void Dispose() { }
    }

    // Tile (0,0) renders FillAt00; every other tile renders a fixed grey. Rendering tile (1,1) signals
    // Reached and then waits for Release, which is open unless a test closes it.
    private sealed class PerTileProvider : ICompositeProvider, IDisposable
    {
        private const byte Other = 0x40;

        public byte FillAt00 { get; set; } = 0xA0;
        public ManualResetEventSlim Reached { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(true);

        public void Dispose()
        {
            Reached.Dispose();
            Release.Dispose();
        }

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst)
        {
            byte fill = tile == new TileIndex(0, 0) ? FillAt00 : Other;
            if (tile == new TileIndex(1, 1))
            {
                Reached.Set();
                Release.Wait(TimeSpan.FromSeconds(10));
            }
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = fill;
                dst[i + 1] = fill;
                dst[i + 2] = fill;
                dst[i + 3] = 0xFF;
            }
            return true;
        }
    }
}
