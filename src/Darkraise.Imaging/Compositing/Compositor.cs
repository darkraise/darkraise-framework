using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

internal sealed class Compositor : IEvictionHandler, IDisposable
{
    private readonly TileStore _store;
    private readonly CompositeCache _cache = new();
    private readonly IDisposable _registration;

    private ICompositeProvider _provider;

    internal ICompositeProvider Provider => Volatile.Read(ref _provider);

    internal CompositeCache CacheForTests => _cache;

    public Compositor(ICompositeProvider provider, TileStore store)
    {
        _provider = provider;
        _store = store;
        _registration = store.Memory.Register("composite-cache", this, EvictionTier.DerivedData);
    }

    /// <summary>
    /// Swap the composite source — entering or leaving Develop (doc 01 §Composite providers). Every
    /// cached tile came from the outgoing provider and the cache key carries no provider identity, so
    /// the whole cache goes with it.
    /// <para>Dropping the cache is not sufficient on its own: composites run concurrently on the
    /// worker lanes, and a render that read the outgoing provider before this call can reach its
    /// cache insert after <c>DropAll</c> has already run — nothing invalidates afterwards, so that
    /// stale tile would be served until an unrelated edit happened to drop its key. Every render
    /// therefore stamps the generation it began under, and <see cref="CompositeCache.InvalidateAll"/>
    /// raises a floor that refuses every insert stamped before it. The bump, the floor and the drop
    /// land under one acquisition of the cache's gate, so no render can read a stamp past the bump and
    /// still find a tile from the outgoing provider. A render in flight still RETURNS its own tile to
    /// the caller that asked for it, which is the same already-superseded frame it was always going to
    /// return; it just no longer poisons the cache for everyone after it.</para>
    /// <para>Order is load-bearing: publish the provider, THEN invalidate. A render that reads a stamp
    /// at or after the invalidate is guaranteed by that ordering to read the new provider too, so no
    /// render can be stamped current while holding the outgoing provider.</para>
    /// </summary>
    internal void SetProvider(ICompositeProvider provider)
    {
        // Publish the provider, THEN invalidate: a render whose stamp is at or after the invalidate's
        // bump is guaranteed by that order to read the new provider as well.
        Volatile.Write(ref _provider, provider);
        _cache.InvalidateAll(_store.Pool);
    }

    /// <summary>
    /// The stamp a render hands to <see cref="CompositeTile(DocumentRevision, int, int, TileIndex, CancellationToken)"/>.
    /// Read it BEFORE pinning the revision the render will composite: a revision is always published
    /// before the invalidate that bumps the stamp, so a render that pinned a superseded revision
    /// necessarily read an older stamp, and every key the edit dirtied refuses it.
    /// </summary>
    internal int TakeStamp() => _cache.Generation;

    public TileReadLease CompositeTile(
        DocumentRevision revision,
        int stamp,
        int level,
        TileIndex tile,
        CancellationToken ct
    )
    {
        var key = new CompositeKey(level, tile);
        if (_cache.TryAcquire(key, _store.Pool, out int cached)) // hit: lease ref AddRef'd under the lock
        {
            _store.Diagnostics.AddCompositeCacheHits(1);
            return TileReadLease.OwningMaterialized(_store.Pool, cached, _store.Pool.Get(cached));
        }

        // The caller read its stamp before its pin, and so before this read (SetProvider writes them
        // the other way round): a render stamped at or after a provider swap reads the new provider.
        var provider = Volatile.Read(ref _provider);
        var (handle, buffer) = _store.Pool.Rent(revision.Format); // ref=1: our candidate cache ref
        buffer.Regenerable = true; // composites are DerivedData: never spilled, only dropped via the cache
        try
        {
            if (level == 0)
            {
                if (!provider.RenderBaseTile(revision, tile, buffer.Data!))
                    buffer.Data!.AsSpan().Clear(); // transparent
            }
            else if (!provider.TryRenderLevelTile(revision, level, tile, buffer.Data!))
            {
                RenderPyramidTile(revision, stamp, level, tile, buffer.Data!, ct);
            }
            buffer.Seal();
        }
        catch
        {
            _store.Pool.Release(TileRef.Buffer(handle)); // exception safety: don't leak the rent
            throw;
        }

        switch (_cache.TryInsertOrAcquire(key, handle, stamp, _store.Pool, out int finalHandle))
        {
            case CompositeInsert.Superseded:
                // The composite source was swapped, or the document edited, under this render. Hand
                // the tile to the caller that asked for it — our Rent ref becomes the lease's — but do
                // not cache what a later reader would be served as current.
                _store.Diagnostics.AddCompositesRefused(1);
                return TileReadLease.OwningMaterialized(_store.Pool, handle, buffer);
            case CompositeInsert.Inserted:
                _store.Diagnostics.AddTilesRecomposited(1); // we won: our tile is now cached
                break;
            default:
                _store.Pool.Release(TileRef.Buffer(handle)); // lost the race: drop our loser (winner AddRef'd under lock)
                break;
        }
        return TileReadLease.OwningMaterialized(
            _store.Pool,
            finalHandle,
            _store.Pool.Get(finalHandle)
        );
    }

    private void RenderPyramidTile(
        DocumentRevision revision,
        int stamp,
        int level,
        TileIndex tile,
        Span<byte> dst,
        CancellationToken ct
    )
    {
        dst.Clear();
        for (int q = 0; q < 4; q++) // four level-(level-1) child tiles
        {
            int cx = tile.X * 2 + (q & 1),
                cy = tile.Y * 2 + (q >> 1);
            ct.ThrowIfCancellationRequested();
            // The parent's stamp, not a fresh one: every child belongs to the same pinned revision.
            using var child = CompositeTile(revision, stamp, level - 1, new TileIndex(cx, cy), ct);
            PyramidMath.Downsample2x2(child.Pixels, dst, q & 1, q >> 1, revision.Format);
        }
    }

    /// <summary>
    /// Drops the composited tiles an edit has made wrong, so the next frame rebuilds them.
    ///
    /// <para><b>The drop stamp is what makes the drop stick.</b> The cache key is a level and a tile
    /// index and nothing else — no revision, no content version — so a cached tile is only ever as
    /// current as the last call to this method says it is. Composites run on the worker lanes and
    /// their cancellation is cooperative, so a render for the revision this edit supersedes can still
    /// be mid-tile here and reach its insert AFTER the drops below have run. Its tile would then sit in
    /// the cache wearing the new revision's key, and the very render this edit is about to schedule
    /// would be served that picture as a cache HIT — the previous parameters, composited under the new
    /// ones, with nothing left to invalidate them. That is a develop preview that never goes away when
    /// the pointer leaves the preset row (v0.24). So every key named here records the generation it
    /// was invalidated at, cached or not, and <see cref="CompositeCache"/> refuses an insert for that
    /// key stamped before it. Keys this edit did not name keep caching as normal.</para>
    ///
    /// <para>The bump and every drop land in ONE acquisition of the cache's gate. Split, a render
    /// stamped after the bump could recurse into a pyramid parent, hit a child the drop loop had not
    /// reached yet, and cache a parent built from the superseded picture under a current stamp. The
    /// stamp is also compared under the same gate as the insert, so there is no gap between a render's
    /// comparison and its insert for an invalidate to slip into.</para>
    /// </summary>
    public void Invalidate(ReadOnlySpan<TileIndex> dirtyL0Tiles)
    {
        var keys = new CompositeKey[dirtyL0Tiles.Length * 8];
        int n = 0;
        foreach (var t in dirtyL0Tiles)
        {
            keys[n++] = new CompositeKey(0, t);
            for (int level = 1; level <= 7; level++) // covering higher-level texels
                keys[n++] = new CompositeKey(level, new TileIndex(t.X >> level, t.Y >> level));
        }
        _cache.InvalidateKeys(keys.AsSpan(0, n), _store.Pool);
    }

    // composites are DerivedData: marked Regenerable so the tile pool's spill walk skips them, and
    // reclaimed only via this cache's TryRelease — never spilled to scratch (regenerable data).
    long IEvictionHandler.TrySpill(long targetBytes) => 0; // regenerable: never spilled

    long IEvictionHandler.TryRelease(long targetBytes) =>
        _cache.Evict(targetBytes, _store.Pool, TileFormat.Bgra16.BytesPerTile);

    public void Dispose()
    {
        _cache.DropAll(_store.Pool); // release every cached Regenerable tile ref (I1)
        _registration.Dispose(); // then unregister from the memory manager's eviction roster
    }
}
