using System.Collections.Concurrent;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

internal sealed class TileBufferPool : IEvictionHandler, IDisposable
{
    private readonly MemoryManager _memory;
    private TileBuffer?[] _slots = new TileBuffer?[1024];
    private readonly ConcurrentQueue<int> _freeHandles = new();
    private readonly ConcurrentDictionary<TileFormat, ConcurrentQueue<byte[]>> _arrayPool = new();
    private readonly Lock _growGate = new();
    private int _nextHandle;
    private long _residentBytes;
    private long _idleBytes;
    private int _clockHand;

    public TileBufferPool(MemoryManager memory)
    {
        _memory = memory;
        memory.Register("tile-pool", this, EvictionTier.LayerTiles);
    }

    internal ScratchFile? Scratch { get; set; }

    public long ResidentBytes => Volatile.Read(ref _residentBytes);

    public (int Handle, TileBuffer Buffer) Rent(TileFormat format)
    {
        _memory.EnsureBudget(format.BytesPerTile);
        var data = TakeArray(format);
        var buffer = new TileBuffer { Data = data, Format = format };
        Interlocked.Add(ref _residentBytes, format.BytesPerTile);
        _memory.DebitResident(format.BytesPerTile);
        int handle = _freeHandles.TryDequeue(out var reused) ? reused : Interlocked.Increment(ref _nextHandle) - 1;
        lock (_growGate)
        {
            if (handle >= _slots.Length)
            {
                var grown = _slots;
                Array.Resize(ref grown, Math.Max(_slots.Length * 2, handle + 1));
                Volatile.Write(ref _slots, grown);
            }
            _slots[handle] = buffer;
        }
        return (handle, buffer);
    }

    private byte[] TakeArray(TileFormat format)
    {
        int size = format.BytesPerTile;
        if (_arrayPool.TryGetValue(format, out var idle) && idle.TryDequeue(out var array))
        {
            Interlocked.Add(ref _idleBytes, -size);
            return array;
        }
        DropIdle(_memory.BudgetBytes - _memory.Status.ResidentBytes - size, null);
        return new byte[size];
    }

    // Arrays no tile holds are kept for the next tile of their format, but they are memory all the same: together they
    // stay within an eighth of the budget and within what the resident bytes leave of it, and the rest goes to the GC.
    private void ReturnArray(TileFormat format, byte[] array)
    {
        int size = format.BytesPerTile;
        long budget = _memory.BudgetBytes;
        long room = Math.Min(budget / 8, budget - _memory.Status.ResidentBytes);
        DropIdle(room - size, format);
        if (Interlocked.Add(ref _idleBytes, size) > room)
            Interlocked.Add(ref _idleBytes, -size);
        else
            _arrayPool.GetOrAdd(format, _ => new()).Enqueue(array);
    }

    private void DropIdle(long target, TileFormat? except)
    {
        if (Interlocked.Read(ref _idleBytes) <= Math.Max(0, target))
            return;
        foreach (var (format, idle) in _arrayPool)
        {
            if (format == except)
                continue;
            while (Interlocked.Read(ref _idleBytes) > target && idle.TryDequeue(out _))
                Interlocked.Add(ref _idleBytes, -format.BytesPerTile);
        }
    }

    public TileBuffer Get(int handle) =>
        Volatile.Read(ref _slots)[handle] ?? throw new InvalidOperationException("Dead tile handle.");

    public void AddRef(TileRef r)
    {
        if (!r.IsUniform)
            Get(r.BufferHandle).AddRef();
    }

    // Drop the transient reference Rent hands out (the SurfaceWriter's ownership of a freshly
    // materialized tile). Identical to Release; named for the surface-adoption handoff call site,
    // where the adopting revision has already AddRef'd the tile and must be left its sole owner.
    public void ReleaseWriterRef(TileRef r) => Release(r);

    public void Release(TileRef r)
    {
        if (r.IsUniform)
            return;
        int handle = r.BufferHandle;
        var buffer = Get(handle);
        if (buffer.Release()) // false while a read lease still pins the buffer
            Reclaim(handle, buffer);
    }

    // Returns the backing array (or scratch slot) and recycles the handle. Runs exactly once, driven
    // by whichever of the last owner-release / last lease-unpin happens second: reclaiming a buffer a
    // TileReadLease still pins would hand its array back to _arrayPool under the reader, so the array
    // could be re-rented and written by another tile while that reader is still reading it.
    internal void Reclaim(int handle, TileBuffer buffer)
    {
        lock (buffer)
        {
            if (buffer.Data is { } data)
            {
                Interlocked.Add(ref _residentBytes, -buffer.Format.BytesPerTile);
                _memory.CreditResident(buffer.Format.BytesPerTile);
                ReturnArray(buffer.Format, data);
                buffer.Data = null; // mark freed so a concurrent TrySpill skips it
            }
            else if (buffer.ScratchSlot >= 0)
            {
                Scratch?.Free(buffer.ScratchSlot);
                buffer.ScratchSlot = -1; // mark freed so a concurrent EnsureResident/TrySpill skips it
            }
        }
        lock (_growGate)
            _slots[handle] = null;
        _freeHandles.Enqueue(handle);
    }

    // A read lease owns no ref of its own, so it can lose the race with the tile's last Release and
    // must then fail rather than resurrect a buffer whose array is already back in _arrayPool. The
    // failure is the same dead-handle error Get raises once that reclaim finishes nulling the slot,
    // so a caller racing a reclaim sees one outcome rather than depending on where it landed.
    // This closes the use-after-free, not handle ABA: identity across Get→TryPin holds only while
    // the caller owns a ref to the revision that owns the tile; without it a recycled handle can pin
    // a different live tile's re-rented buffer and TryPin silently succeeds on the wrong pixels.
    public TileReadLease Lease(int handle)
    {
        var buffer = Get(handle); // may already be reclaimed: the slot is nulled last
        if (!buffer.TryPin(out bool reclaimOwed))
        {
            if (reclaimOwed) // the Release that beat us had already deferred its reclaim to this pin
                Reclaim(handle, buffer);
            throw new InvalidOperationException("Dead tile handle.");
        }
        var lease = TileReadLease.Pinned(this, handle, buffer);
        try
        {
            buffer.Touch();
            EnsureResident(buffer);
        }
        catch
        {
            lease.Dispose(); // a failed unspill must not leak the pin, nor the reclaim it now owes
            throw;
        }
        return lease;
    }

    // The lock is taken for a resident tile too: a spill under way still shows Data while it copies, and has already
    // read the pin count. Waiting for it here means a pin is either seen by the spill or finds the tile spilled.
    private void EnsureResident(TileBuffer buffer)
    {
        lock (buffer)
        {
            if (buffer.Data is not null)
                return;
            // Both markers cleared means Reclaim already ran. This has to be read under the same
            // lock Reclaim writes them under: outside it, the ScratchSlot = -1 store below is
            // briefly visible while Data is still null and reads as a reclaimed buffer.
            if (buffer.ScratchSlot < 0)
                throw new InvalidOperationException("Dead tile handle.");
            var data = TakeArray(buffer.Format);
            Scratch!.ReadBack(buffer.ScratchSlot, data);
            Scratch.Free(buffer.ScratchSlot);
            buffer.ScratchSlot = -1;
            buffer.Data = data;
            Interlocked.Add(ref _residentBytes, buffer.Format.BytesPerTile);
            _memory.DebitResident(buffer.Format.BytesPerTile);
        }
    }

    // Spill one specific sealed, unpinned, resident buffer to scratch on demand — the undo log drives
    // this oldest-first for its uniquely-retained Before pre-images (doc 11 §Budget participation).
    // Returns the resident bytes reclaimed, or 0 when the buffer is gone, already spilled, unsealed,
    // pinned, or scratch is absent/frozen. A scratch write failure surfaces as ScratchStorageException
    // (the log then drops the entry as its last resort) — unlike the clock-LRU TrySpill above, which
    // swallows it because it is a best-effort background sweep.
    internal long TrySpillBuffer(int handle)
    {
        if (Scratch is null || _memory.SpillFrozen)
            return 0;
        var slots = Volatile.Read(ref _slots);
        if (handle < 0 || handle >= slots.Length)
            return 0;
        var buffer = slots[handle];
        if (buffer is null || !buffer.IsSealed)
            return 0;
        lock (buffer)
        {
            if (buffer.Data is not { } data || buffer.IsPinned)
                return 0;
            buffer.ScratchSlot = Scratch.Spill(data);
            buffer.Data = null;
            long bytes = buffer.Format.BytesPerTile;
            Interlocked.Add(ref _residentBytes, -bytes);
            _memory.CreditResident(bytes);
            ReturnArray(buffer.Format, data);
            return bytes;
        }
    }

    long IEvictionHandler.TrySpill(long targetBytes)
    {
        if (Scratch is null || _memory.SpillFrozen)
            return 0;
        long reclaimed = 0;
        var slotsArr = Volatile.Read(ref _slots);
        int span = slotsArr.Length;
        for (int walked = 0; walked < span * 2 && reclaimed < targetBytes; walked++)
        {
            int handle = (Interlocked.Increment(ref _clockHand) & int.MaxValue) % Math.Max(span, 1);
            var buffer = slotsArr[handle];
            if (buffer is null || buffer.Data is null || !buffer.IsSealed || buffer.IsPinned || buffer.Regenerable)
                continue;
            if (buffer.ConsumeSecondChance())
                continue; // second chance (doc 01 clock LRU)
            lock (buffer)
            {
                if (buffer.Data is not { } data || buffer.IsPinned || buffer.Regenerable)
                    continue;
                try
                {
                    buffer.ScratchSlot = Scratch.Spill(data);
                }
                catch (ScratchStorageException)
                {
                    return reclaimed; // frozen; stop trying
                }
                buffer.Data = null;
                Interlocked.Add(ref _residentBytes, -buffer.Format.BytesPerTile);
                _memory.CreditResident(buffer.Format.BytesPerTile);
                ReturnArray(buffer.Format, data);
                reclaimed += buffer.Format.BytesPerTile;
            }
        }
        return reclaimed;
    }

    long IEvictionHandler.TryRelease(long targetBytes) => 0;

    public void Dispose() { /* arrays are GC-collected; scratch owned by EngineRuntime */
    }
}
