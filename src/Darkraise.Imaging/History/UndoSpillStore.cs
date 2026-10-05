using Darkraise.Imaging;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging;

// doc 11 §Budget participation & the ≥200-step guarantee. Pushes an undo entry's uniquely-retained
// Before pre-image tiles out to the doc-01 scratch file the tile pool already owns, freeing their
// resident bytes while the history anchor keeps the entry fully undoable. There is no separate
// reconstruct step: un-spill is the pool's own on-demand path — when undo/redo/jump republishes a
// spilled entry's anchor, the first Lease of a spilled tile reads it back from scratch (doc 01 §Task
// 10). Raw per-tile bytes only (no .dfp codec — that is the recovery store's concern, doc 11 Task 18).
internal sealed class UndoSpillStore
{
    private readonly TileBufferPool _pool;

    public UndoSpillStore(TileBufferPool pool) => _pool = pool;

    // Move every buffer-backed Before pre-image in the bundle to scratch. Returns the actual resident
    // bytes reclaimed — already-spilled, released, uniform, or pinned pre-images contribute nothing.
    // Propagates ScratchStorageException so the caller can drop the entry as its last resort when the
    // scratch drive fails (doc 11 §Error handling).
    public long Spill(TileDeltaBundle bundle)
    {
        long freed = 0;
        foreach (var set in bundle.Sets)
        foreach (var d in set.Deltas)
            if (!d.Before.IsUniform)
                freed += _pool.TrySpillBuffer(d.Before.BufferHandle);
        return freed;
    }
}
