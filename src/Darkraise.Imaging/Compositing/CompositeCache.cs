using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

internal readonly record struct CompositeKey(int Level, TileIndex Tile);

/// <summary>What became of a render's candidate tile when it offered it to the cache.</summary>
internal enum CompositeInsert
{
    /// <summary>Cached. The candidate is the cache's now, and its lease ref is AddRef'd.</summary>
    Inserted,

    /// <summary>Another render cached this key first. finalHandle is the winner, AddRef'd; the caller
    /// releases its own losing candidate.</summary>
    Lost,

    /// <summary>An invalidation landed while this render was working, so nothing was cached and nothing
    /// AddRef'd. The caller keeps its candidate and hands it to whoever asked for the tile.</summary>
    Superseded,
}

internal sealed class CompositeCache
{
    private readonly Dictionary<CompositeKey, int> _handles = new(); // key → tile-buffer handle (cache owns 1 ref)
    private readonly LinkedList<CompositeKey> _lru = new();
    private readonly Dictionary<CompositeKey, LinkedListNode<CompositeKey>> _nodes = new();
    private readonly Lock _gate = new();

    // The generation at which each key was last invalidated, written whether or not the key was cached at
    // that moment. An ABSENT key is the common case — an invalidate dropped it and nothing has re-cached it
    // yet — and a render pinned to the superseded revision must still be refused for it, which a stamp
    // stored beside the cached entry could never do. Bounded by the key space: every level-0 tile and its
    // seven covering texels.
    private readonly Dictionary<CompositeKey, int> _dropStamps = new();

    private int _generation;

    // Every stamp older than this was issued before a whole-cache invalidate (a provider swap).
    private int _floor;

    // Test seam: runs inside the invalidate, after the bump and before any drop, with the gate held.
    internal Action? InsideInvalidateForTests;

    /// <summary>
    /// The stamp a render reads BEFORE it pins the revision it will composite, and hands back to
    /// <see cref="TryInsertOrAcquire"/>. Read under the gate, so a render that reads a stamp at or after an
    /// invalidate's bump also sees every drop that invalidate makes.
    /// </summary>
    public int Generation
    {
        get
        {
            lock (_gate)
                return _generation;
        }
    }

    /// <summary>
    /// Declares <paramref name="keys"/> stale in ONE acquisition of the gate: the bump and every drop land
    /// together. Split, a render stamped after the bump could hit a child the drop loop had not reached yet
    /// and cache a pyramid parent built from the superseded picture under a current stamp, with nothing left
    /// to invalidate it.
    /// </summary>
    public void InvalidateKeys(ReadOnlySpan<CompositeKey> keys, TileBufferPool pool)
    {
        lock (_gate)
        {
            _generation++;
            InsideInvalidateForTests?.Invoke();
            foreach (var key in keys)
            {
                _dropStamps[key] = _generation;
                DropUnlocked(key, pool);
            }
        }
    }

    /// <summary>Declares every key stale: a provider swap, where the whole cache came from the old source.</summary>
    public void InvalidateAll(TileBufferPool pool)
    {
        lock (_gate)
        {
            _generation++;
            _floor = _generation;
            _dropStamps.Clear(); // every recorded stamp is now older than the floor
            DropAllUnlocked(pool);
        }
    }

    public bool TryAcquire(CompositeKey key, TileBufferPool pool, out int handle)
    {
        lock (_gate)
        {
            if (_handles.TryGetValue(key, out handle))
            {
                _lru.Remove(_nodes[key]);
                _lru.AddFirst(_nodes[key]); // most-recently-used
                pool.AddRef(TileRef.Buffer(handle)); // +1 for the returned lease, under the lock
                return true;
            }
            return false;
        }
    }

    // Offers `candidate` for `key` on behalf of a render that passes the stamp it read before pinning
    // the revision it composited.
    // See CompositeInsert for what each outcome obliges the caller to do with the handles; on Inserted
    // and Lost the returned `finalHandle` has had its lease ref AddRef'd under the lock.
    public CompositeInsert TryInsertOrAcquire(
        CompositeKey key,
        int candidate,
        int stamp,
        TileBufferPool pool,
        out int finalHandle
    )
    {
        lock (_gate)
        {
            // Compared under the gate the insert itself takes, which is the whole point of the stamp
            // living on this type: there is no instant between "still current" and "in the table" for
            // an invalidation to slip into.
            // Refused only for a key an invalidate named after this render read its stamp, or after a
            // whole-cache invalidate. Clean keys cache as normal during an overlapping edit.
            if (
                stamp < _floor
                || (_dropStamps.TryGetValue(key, out int dropped) && stamp < dropped)
            )
            {
                finalHandle = candidate;
                return CompositeInsert.Superseded;
            }
            if (_handles.TryGetValue(key, out finalHandle))
            {
                _lru.Remove(_nodes[key]);
                _lru.AddFirst(_nodes[key]);
                pool.AddRef(TileRef.Buffer(finalHandle)); // +1 lease ref on the winner
                return CompositeInsert.Lost;
            }
            _handles[key] = candidate;
            _nodes[key] = _lru.AddFirst(key);
            pool.AddRef(TileRef.Buffer(candidate)); // +1 lease ref on our insert
            finalHandle = candidate;
            return CompositeInsert.Inserted;
        }
    }

    // Eviction only. An evicted key is not stale, so it records no drop stamp.
    public void Drop(CompositeKey key, TileBufferPool pool)
    {
        lock (_gate)
            DropUnlocked(key, pool);
    }

    // Release every cached tile's ref and empty the cache — called when the owning Compositor is
    // disposed (document close) so the composite cache's AddRef'd Regenerable tiles do not outlive it.
    public void DropAll(TileBufferPool pool)
    {
        lock (_gate)
            DropAllUnlocked(pool);
    }

    private void DropUnlocked(CompositeKey key, TileBufferPool pool)
    {
        if (!_handles.Remove(key, out int handle))
            return;
        _lru.Remove(_nodes[key]);
        _nodes.Remove(key);
        pool.Release(TileRef.Buffer(handle)); // release the cache's ref
    }

    private void DropAllUnlocked(TileBufferPool pool)
    {
        foreach (var handle in _handles.Values)
            pool.Release(TileRef.Buffer(handle));
        _handles.Clear();
        _nodes.Clear();
        _lru.Clear();
    }

    public long Evict(long targetBytes, TileBufferPool pool, int bytesPerTile)
    {
        long freed = 0;
        while (freed < targetBytes)
        {
            CompositeKey key;
            lock (_gate)
            {
                if (_lru.Last is null)
                    break;
                key = _lru.Last.Value;
            }
            Drop(key, pool);
            freed += bytesPerTile;
        }
        return freed;
    }
}
