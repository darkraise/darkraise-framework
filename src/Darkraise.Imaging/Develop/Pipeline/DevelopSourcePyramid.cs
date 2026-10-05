using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// A cached pyramid over one develop source surface, independent of any develop parameters.
/// <para>Keyed on the source alone: <see cref="GetTile"/> takes only a level and a tile index, never a
/// parameter or plan, so a slider drag that republishes parameters on every frame cannot touch this
/// cache. That is the entire point -- rebuilding it on a parameter change would restore the
/// full-resolution recomposite cost <see cref="ICompositeProvider.TryRenderLevelTile"/> exists to
/// avoid. Levels above 0 are cached; level 0 reads <paramref name="source"/> directly, since it is
/// already-materialized storage rather than anything this type computes.</para>
/// </summary>
internal sealed class DevelopSourcePyramid : IEvictionHandler, IDisposable, IDevelopLevelSource
{
    private readonly TileSurface _source;
    private readonly TileStore _store;
    private readonly CompositeCache _cache = new();
    private readonly IDisposable _registration;
    private int _buildCount;

    // Every time RenderLevel actually ran -- i.e. the recompute a cache hit is supposed to avoid --
    // counted at the render, not gated on winning the insert race: a redundant rebuild that still
    // loses TryInsertOrAcquire (another thread's build already occupies the slot) did the expensive
    // work regardless, and a counter that only credited the winner would hide that. Internal so the
    // cache tests can assert on it.
    internal int BuildCount => Volatile.Read(ref _buildCount);

    public TileFormat Format => _source.Format;

    public SizeI Size => _source.Size;

    public DevelopSourcePyramid(TileSurface source, TileStore store)
    {
        _source = source;
        _store = store;
        _registration = store.Memory.Register(
            "develop-source-pyramid",
            this,
            EvictionTier.DerivedData
        );
    }

    public TileReadLease GetTile(int level, TileIndex tile, CancellationToken ct)
    {
        if (level == 0)
            return _source.ReadTile(tile);

        var key = new CompositeKey(level, tile);
        if (_cache.TryAcquire(key, _store.Pool, out int cached)) // hit: lease ref AddRef'd under the lock
            return TileReadLease.OwningMaterialized(_store.Pool, cached, _store.Pool.Get(cached));

        var (handle, buffer) = _store.Pool.Rent(_source.Format); // ref=1: our candidate cache ref
        buffer.Regenerable = true; // DerivedData: never spilled, only dropped via the cache
        try
        {
            RenderLevel(level, tile, buffer.Data!, ct);
            buffer.Seal();
            Interlocked.Increment(ref _buildCount); // materialized, win or lose the insert race below
        }
        catch
        {
            _store.Pool.Release(TileRef.Buffer(handle)); // exception safety: don't leak the rent
            throw;
        }

        // This cache has no invalidation protocol of its own: nothing ever bumps its generation,
        // because the pyramid is keyed on a source surface that does not change for its lifetime. So
        // it hands back the stamp it just read and CompositeInsert.Superseded is unreachable here —
        // only the ordinary lost-the-race outcome, which owes the pool its redundant build.
        if (
            _cache.TryInsertOrAcquire(
                key,
                handle,
                _cache.Generation,
                _store.Pool,
                out int finalHandle
            ) == CompositeInsert.Lost
        )
            _store.Pool.Release(TileRef.Buffer(handle));

        return TileReadLease.OwningMaterialized(
            _store.Pool,
            finalHandle,
            _store.Pool.Get(finalHandle)
        );
    }

    private void RenderLevel(int level, TileIndex tile, Span<byte> dst, CancellationToken ct)
    {
        for (int q = 0; q < 4; q++) // four level-(level-1) child tiles
        {
            int cx = tile.X * 2 + (q & 1),
                cy = tile.Y * 2 + (q >> 1);
            ct.ThrowIfCancellationRequested();
            using var child = GetTile(level - 1, new TileIndex(cx, cy), ct);
            PyramidMath.Downsample2x2(child.Pixels, dst, q & 1, q >> 1, _source.Format);
        }
    }

    // Mirrors Compositor's own IEvictionHandler implementation: DerivedData is dropped, never spilled.
    long IEvictionHandler.TrySpill(long targetBytes) => 0;

    long IEvictionHandler.TryRelease(long targetBytes) =>
        _cache.Evict(targetBytes, _store.Pool, _source.Format.BytesPerTile);

    public void Dispose()
    {
        _cache.DropAll(_store.Pool); // release every cached Regenerable tile ref
        _registration.Dispose(); // then unregister from the memory manager's eviction roster
    }
}
