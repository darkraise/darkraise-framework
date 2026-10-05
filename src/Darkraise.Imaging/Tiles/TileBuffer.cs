using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

internal sealed class TileBuffer
{
    public byte[]? Data; // null while spilled (Task 10)
    public long ScratchSlot = -1;
    public TileFormat Format;
    public bool IsSealed;
    internal bool Regenerable;
    private int _refCount = 1;
    private int _pinCount;
    private int _secondChance;
    private int _reclaimed;

    public void AddRef() => Interlocked.Increment(ref _refCount);

    // The two counters are independent and both must be zero before the backing array may be
    // recycled: _refCount tracks ownership (a revision/tree or cache entry that wants the tile to
    // exist), _pinCount tracks transient TileReadLeases actively reading Data. Either one can be the
    // last to reach zero, so both Release and Unpin funnel through TryClaimReclaim and exactly one
    // caller is told to reclaim.
    public bool Release() => Interlocked.Decrement(ref _refCount) == 0 && TryClaimReclaim();

    // Sound only where the caller already owns a ref: that holds _refCount above zero, which is what
    // keeps a concurrent TryClaimReclaim from electing itself. Any other pin must use TryPin.
    public void Pin() => Interlocked.Increment(ref _pinCount);

    public bool Unpin() => Interlocked.Decrement(ref _pinCount) == 0 && TryClaimReclaim();

    // A pin taken without owning a ref races the last Release, so it mirrors DocumentRevision's
    // TryRetain and refuses at zero rather than resurrecting a buffer whose reclaim is already
    // unstoppable. The pin is speculative and validated afterwards: both steps are interlocked and
    // therefore globally ordered, so a Release driving _refCount to zero either observes this pin
    // (and defers its reclaim to the retreat below) or is observed by the _refCount read (and this
    // pin backs out). reclaimOwed reports the retreat inheriting that deferred reclaim — ignoring it
    // would strand the buffer, since the Release that deferred will not come back.
    public bool TryPin(out bool reclaimOwed)
    {
        Pin();
        if (Volatile.Read(ref _refCount) > 0)
        {
            reclaimOwed = false;
            return true;
        }
        reclaimOwed = Unpin();
        return false;
    }

    public bool IsPinned => Volatile.Read(ref _pinCount) > 0;

    // Called only by the thread that just drove one counter to zero; it re-reads the other. The two
    // decrements are interlocked (globally ordered), so whichever lands second is guaranteed to
    // observe the first — at least one caller sees both counters at zero and no buffer is stranded.
    // The exchange then elects a single reclaimer. AddRef stays unconditional because its callers
    // already own a ref (a TileRef holder owns one by canon), so it cannot observe zero; pins have
    // no such owner and go through TryPin instead.
    // _reclaimed is never reset, which is safe only because Rent allocates a fresh TileBuffer per
    // tile and recycles the handle rather than this object: pooling TileBuffer instances would leave
    // every reused one permanently unreclaimable.
    private bool TryClaimReclaim() =>
        Volatile.Read(ref _pinCount) == 0
        && Volatile.Read(ref _refCount) == 0
        && Interlocked.Exchange(ref _reclaimed, 1) == 0;

    public void Seal() => IsSealed = true;

    public void Touch() => Volatile.Write(ref _secondChance, 1);

    public bool ConsumeSecondChance() => Interlocked.Exchange(ref _secondChance, 0) == 1;
}
