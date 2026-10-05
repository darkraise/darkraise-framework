using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

public sealed class TileReadLease : IDisposable
{
    private readonly TileBuffer _buffer;
    private readonly TileBufferPool? _pool; // null for store-less buffers the pool never owned
    private readonly int _handle;
    private readonly bool _ownsRef;
    private int _disposed;

    // A lease pins for its whole lifetime; every reclaim is gated on the pin count being zero and
    // the spill paths skip a pinned buffer, so the array stays the reader's alone once the pin is
    // established. Establishing it is the delicate part: only an owned ref holds _refCount off zero,
    // so a pin taken without one (TileSurface.ReadTile, SurfaceWriter) races the last Release and is
    // routed through TileBufferPool.Lease, which pins via TryPin and fails rather than resurrect a
    // dead buffer. The constructor therefore does not pin — each entry point pins as it is entitled.
    private TileReadLease(TileBufferPool? pool, int handle, TileBuffer buffer, bool ownsRef)
    {
        _pool = pool;
        _handle = handle;
        _buffer = buffer;
        _ownsRef = ownsRef;
    }

    // Store-less buffers (SelectionCoverage's shared uniform mask) have no pool to reclaim them and
    // never drop their ref, so this pin cannot race anything.
    internal TileReadLease(TileBuffer buffer)
        : this(null, -1, buffer, ownsRef: false)
    {
        buffer.Pin();
    }

    // The caller hands over a ref it already holds (a fresh Rent, or a cache hit AddRef'd under the
    // cache lock), so _refCount is above zero here and the pin cannot race a reclaim.
    internal static TileReadLease OwningMaterialized(
        TileBufferPool pool,
        int handle,
        TileBuffer buffer
    )
    {
        buffer.Pin();
        return new TileReadLease(pool, handle, buffer, ownsRef: true);
    }

    // Already pinned by TileBufferPool.Lease, which owns the fallible half of the pin protocol.
    internal static TileReadLease Pinned(TileBufferPool pool, int handle, TileBuffer buffer) =>
        new(pool, handle, buffer, ownsRef: false);

    // Never null on a live lease: the pin holds off both reclaim and spill, and Lease unspills
    // before handing the lease out. Null means the pin protocol was broken and the reader lost its
    // buffer — degrading to an empty span here would composite zeros instead of saying so.
    public ReadOnlySpan<byte> Pixels =>
        _buffer.Data
        ?? throw new InvalidOperationException("Tile buffer freed under a read lease.");

    public TileFormat Format => _buffer.Format;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        // Unpin first: an owning lease still holds its own ref here, so any reclaim falls to the
        // Release below; a pin-only lease whose owners already left reclaims on this last unpin.
        if (_buffer.Unpin() && _pool is not null)
            _pool.Reclaim(_handle, _buffer);
        if (_ownsRef)
            _pool!.Release(TileRef.Buffer(_handle));
    }
}
