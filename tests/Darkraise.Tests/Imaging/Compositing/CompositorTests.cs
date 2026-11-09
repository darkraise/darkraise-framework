using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class CompositorTests
{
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

    private static (TileStore, DocumentRevision, Compositor) Setup(int px, byte fill)
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var content = TileSurface.CreateUniform(
            new SizeI(px, px),
            TileFormat.Bgra8,
            (ulong)(fill | (uint)fill << 8 | (uint)fill << 16 | 0xFF000000u),
            store
        );
        var root = GroupLayer.NewRoot(new SizeI(px, px)).WithChildren(ImmutableArray.Create<LayerNode>(Raster(content)));
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(px, px),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        return (
            store,
            rev,
            new Compositor(new LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text), store)
        );
    }

    [Fact]
    public void CompositeTile_CachesResult_SecondReadDoesNoWork()
    {
        var (store, rev, comp) = Setup(1024, 0x20);
        using (comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), TestContext.Current.CancellationToken)) { }
        long after1 = store.Diagnostics.TilesRecomposited;
        using (
            var lease = comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), TestContext.Current.CancellationToken)
        )
            Assert.Equal(0x20, lease.Pixels[0]);
        Assert.Equal(after1, store.Diagnostics.TilesRecomposited); // cache hit: no recomposite
    }

    [Fact]
    public void Invalidate_RecompositesOnlyDirtyTiles()
    {
        var (store, rev, comp) = Setup(2048, 0x10); // 8×8 tiles
        foreach (var t in TileMath.TilesCovering(new RectI(0, 0, 2048, 2048)))
            comp.CompositeTile(rev, comp.TakeStamp(), 0, t, TestContext.Current.CancellationToken).Dispose();
        long baseline = store.Diagnostics.TilesRecomposited;
        comp.Invalidate([new TileIndex(3, 3), new TileIndex(4, 3)]); // a 100px dab straddling one boundary
        comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(3, 3), TestContext.Current.CancellationToken).Dispose();
        comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(4, 3), TestContext.Current.CancellationToken).Dispose();
        comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), TestContext.Current.CancellationToken).Dispose(); // still cached: no work
        Assert.Equal(baseline + 2, store.Diagnostics.TilesRecomposited);
    }

    [Fact]
    public void ConcurrentSameKeyCompositeAndInvalidate_NoLeakNoDeadHandle()
    {
        var (store, rev, comp) = Setup(1024, 0x20); // 4x4 tiles
        var tiles = new[] { new TileIndex(0, 0), new TileIndex(1, 1), new TileIndex(2, 2) };
        var ct = TestContext.Current.CancellationToken;
        System.Exception? failure = null;
        System.Threading.Tasks.Parallel.For(
            0,
            4000,
            i =>
            {
                try
                {
                    var t = tiles[i % tiles.Length];
                    using (var lease = comp.CompositeTile(rev, comp.TakeStamp(), 0, t, ct))
                        _ = lease.Pixels[0]; // read → throws/garbage on the hit-path race
                    if (i % 5 == 0)
                        comp.Invalidate(new[] { t });
                }
                catch (System.Exception ex)
                {
                    System.Threading.Volatile.Write(ref failure, ex);
                }
            }
        );
        Assert.Null(failure); // no "Dead tile handle" / corruption
        foreach (var t in tiles)
            comp.Invalidate(new[] { t }); // drop everything the loop cached
        Assert.Equal(0, store.Pool.ResidentBytes); // no orphaned cache refs (double-render leak → >0)
    }

    // Writes one flat colour, and on its first render swaps the compositor onto `next`. That models
    // the real interleaving exactly -- a worker that read the outgoing provider and reaches its cache
    // insert after SetProvider's DropAll has already run -- without needing two threads to land in a
    // particular order, so it fails deterministically rather than occasionally.
    private sealed class SwappingProvider(byte fill) : ICompositeProvider
    {
        public Compositor? SwapDuringRender { get; set; }
        public ICompositeProvider? Next { get; set; }

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default)
        {
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = fill;
                dst[i + 1] = fill;
                dst[i + 2] = fill;
                dst[i + 3] = 0xFF;
            }
            if (SwapDuringRender is { } compositor && Next is { } next)
            {
                SwapDuringRender = null; // once: the swap is the event, not the steady state
                compositor.SetProvider(next);
            }
            return true;
        }
    }

    [Fact]
    public void ATileRenderedBeforeAProviderSwap_IsNotCachedAfterIt()
    {
        // Doc 01 §Composite providers. Entering Develop swaps the composite source and drops the
        // cache; a render already in flight must not repopulate it behind that drop, because on this
        // path DropAll is the ONLY invalidation and nothing runs after it.
        var (store, rev, _) = Setup(512, 0x20);
        var outgoing = new SwappingProvider(0xA0);
        var incoming = new SwappingProvider(0xB0);
        using var comp = new Compositor(outgoing, store);
        outgoing.SwapDuringRender = comp;
        outgoing.Next = incoming;

        var ct = TestContext.Current.CancellationToken;
        using (var first = comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct))
            Assert.Equal(0xA0, first.Pixels[0]); // the caller still gets the frame it asked for

        using var second = comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct);
        Assert.Equal(0xB0, second.Pixels[0]); // and the swapped-away tile was never cached
    }

    // Writes whatever colour it is currently set to, and on its first render invalidates the tile it
    // is in the middle of producing and moves on to the next colour. That models the real interleaving
    // exactly — a worker still compositing the superseded revision when the next edit's Invalidate runs,
    // reaching its cache insert behind it — without needing two threads to land in a particular order,
    // so it fails deterministically rather than occasionally.
    private sealed class InvalidatingProvider : ICompositeProvider
    {
        public byte Fill { get; set; }
        public Compositor? InvalidateDuringRender { get; set; }

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default)
        {
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = Fill;
                dst[i + 1] = Fill;
                dst[i + 2] = Fill;
                dst[i + 3] = 0xFF;
            }
            if (InvalidateDuringRender is { } compositor)
            {
                InvalidateDuringRender = null; // once: the edit is the event, not the steady state
                compositor.Invalidate(new[] { tile });
                Fill = 0xB0; // the edit's own parameters, which every later render must produce
            }
            return true;
        }
    }

    // The composite cache key is a level and a tile index and nothing else, so a cached tile is only
    // as current as the last Invalidate says it is. A render for the revision an edit supersedes can
    // still be mid-tile when that edit invalidates, and reach its insert afterwards — leaving the OLD
    // picture in the cache under the NEW revision's key, where the render the edit schedules is served
    // it as a hit. Nothing invalidates again, so it stays on the canvas: the develop preset preview
    // that never went away when the pointer left its row (v0.24).
    [Fact]
    public void ATileRenderedBeforeAnInvalidate_IsNotCachedAfterIt()
    {
        var (store, rev, _) = Setup(512, 0x20);
        var provider = new InvalidatingProvider { Fill = 0xA0 };
        using var comp = new Compositor(provider, store);
        provider.InvalidateDuringRender = comp;

        var ct = TestContext.Current.CancellationToken;
        using (var first = comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct))
            Assert.Equal(0xA0, first.Pixels[0]); // the caller still gets the frame it asked for

        using var second = comp.CompositeTile(rev, comp.TakeStamp(), 0, new TileIndex(0, 0), ct);
        Assert.Equal(0xB0, second.Pixels[0]); // and the invalidated-away tile was never cached
    }

    // Counts its renders and honours the token on both paths, the way the develop provider does.
    private sealed class CancellableProvider : ICompositeProvider
    {
        public int Renders;

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default) =>
            Render(dst, ct);

        public bool TryRenderLevelTile(
            DocumentRevision revision,
            int level,
            TileIndex tile,
            Span<byte> dst,
            CancellationToken ct = default
        ) => Render(dst, ct);

        private bool Render(Span<byte> dst, CancellationToken ct)
        {
            Renders++;
            ct.ThrowIfCancellationRequested();
            dst.Fill(0x40);
            return true;
        }
    }

    // v0.38 spec §3.5: a cancelled tile render throws out of CompositeTile, whose catch releases the rented
    // buffer, and nothing enters the cache.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ACancelledTileRender_Throws_ReleasesItsBuffer_AndCachesNothing(int level)
    {
        var (store, rev, _) = Setup(512, 0x20);
        var provider = new CancellableProvider();
        using var comp = new Compositor(provider, store);
        long resident = store.Pool.ResidentBytes;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            comp.CompositeTile(rev, comp.TakeStamp(), level, new TileIndex(0, 0), cancelled.Token).Dispose()
        );
        Assert.Equal(resident, store.Pool.ResidentBytes);

        using (
            var lease = comp.CompositeTile(
                rev,
                comp.TakeStamp(),
                level,
                new TileIndex(0, 0),
                TestContext.Current.CancellationToken
            )
        )
            Assert.Equal(0x40, lease.Pixels[0]);
        Assert.Equal(2, provider.Renders);
    }
}
