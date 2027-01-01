using System.Collections.Concurrent;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

public sealed class TileBufferPoolTests
{
    [Fact]
    public void Rent_DebitsBudget_ReleaseAtZeroCreditsIt()
    {
        var store = TileStore.CreateForTests(budgetBytes: 512L * 1024 * 1024);
        var (handle, buffer) = store.Pool.Rent(TileFormat.Bgra8);
        Assert.Equal(TileFormat.Bgra8.BytesPerTile, store.Pool.ResidentBytes);
        var r = TileRef.Buffer(handle);
        store.Pool.AddRef(r); // refcount 2
        store.Pool.Release(r); // refcount 1
        Assert.Equal(TileFormat.Bgra8.BytesPerTile, store.Pool.ResidentBytes);
        store.Pool.Release(r); // refcount 0 → returns to pool
        Assert.Equal(0, store.Pool.ResidentBytes);
    }

    [Fact]
    public void Lease_PinsBufferAndExposesPixels()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var (handle, buffer) = store.Pool.Rent(TileFormat.Alpha8);
        buffer.Data![0] = 0xAB;
        using (var lease = store.Pool.Lease(handle))
        {
            Assert.True(buffer.IsPinned);
            Assert.Equal(0xAB, lease.Pixels[0]);
            Assert.Equal(TileFormat.Alpha8.BytesPerTile, lease.Pixels.Length);
        }
        Assert.False(buffer.IsPinned);
    }

    // A pin-only lease (TileSurface.ReadTile / SurfaceWriter take one without a ref of their own)
    // must keep the buffer alive past its last owning ref: reclaiming at refcount 0 while pinned
    // nulls Data under the reader. Reclamation is owed to the last unpin instead.
    [Fact]
    public void Release_WhileLeasePinned_DefersReclaimUntilLastUnpin()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var (handle, buffer) = store.Pool.Rent(TileFormat.Alpha8);
        buffer.Data![0] = 0xAB;
        long resident = store.Pool.ResidentBytes;

        var lease = store.Pool.Lease(handle); // pin=1, refcount=1
        store.Pool.Release(TileRef.Buffer(handle)); // refcount 1→0 while pinned

        // Length first: it pins the whole tile as still readable, which a per-byte assertion alone
        // would not — a reader that lost its buffer must not look like a reader of a short tile.
        Assert.Equal(TileFormat.Alpha8.BytesPerTile, lease.Pixels.Length);
        Assert.Equal(0xAB, lease.Pixels[0]); // array still intact for the reader
        Assert.Equal(resident, store.Pool.ResidentBytes); // not reclaimed while pinned
        lease.Dispose(); // last unpin reclaims
        Assert.Equal(0, store.Pool.ResidentBytes);
    }

    // The heap-corruption origin: reclaiming a pinned buffer returns its array to _arrayPool, so the
    // next Rent hands the very same array to a different tile while the leaseholder is still reading
    // it — two live owners of one byte[].
    [Fact]
    public void Release_WhileLeasePinned_DoesNotRecycleArrayToAnotherTile()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        var (handle, buffer) = store.Pool.Rent(TileFormat.Alpha8);
        buffer.Data!.AsSpan().Fill(0xAB);

        using var lease = store.Pool.Lease(handle);
        byte[] readerView = buffer.Data!; // the array a mid-read reader is holding onto
        store.Pool.Release(TileRef.Buffer(handle)); // owner drops its last ref mid-read

        var (_, other) = store.Pool.Rent(TileFormat.Alpha8); // must not receive the leased array
        other.Data!.AsSpan().Fill(0xCD);

        Assert.NotSame(readerView, other.Data); // pre-fix: one byte[], two live owners
        foreach (byte b in readerView)
            Assert.Equal(0xAB, b); // pre-fix: the other tile's fill lands in the reader's array
    }

    [Fact]
    public void ConcurrentLeaseAndRelease_NeverReadsRecycledArray()
    {
        var store = TileStore.CreateForTests(2L * 1024 * 1024 * 1024);
        System.Exception? failure = null;
        Parallel.For(
            0,
            4000,
            i =>
            {
                try
                {
                    var (handle, buffer) = store.Pool.Rent(TileFormat.Alpha8);
                    byte sentinel = (byte)(1 + (i % 250));
                    buffer.Data!.AsSpan().Fill(sentinel);
                    using var lease = store.Pool.Lease(handle);
                    byte[] readerView = buffer.Data!; // held across the release, as a real reader does
                    store.Pool.Release(TileRef.Buffer(handle)); // last owner ref drops mid-read
                    Thread.Yield(); // let a concurrent Rent grab the array if it was recycled
                    if (lease.Pixels.Length != TileFormat.Alpha8.BytesPerTile)
                        throw new InvalidOperationException($"tile {i}: buffer reclaimed while leased");
                    foreach (byte b in readerView)
                        if (b != sentinel)
                            throw new InvalidOperationException(
                                $"tile {i}: read {b}, expected {sentinel} — array was recycled while leased"
                            );
                }
                catch (System.Exception ex)
                {
                    Volatile.Write(ref failure, ex);
                }
            }
        );
        Assert.Null(failure);
        Assert.Equal(0, store.Pool.ResidentBytes); // every deferred reclaim ran exactly once
    }

    // The production race the 4000-way loop above cannot reach: it rents a private handle per
    // iteration, so no thread ever releases a handle another is leasing. Here both threads meet on
    // the SAME handle — a reader taking a pin-only lease against the last owner dropping its ref.
    // Only two outcomes are legal: the pin lands first and the reader gets the whole intact tile, or
    // the release wins and Lease refuses. Reading a reclaimed buffer is not among them.
    [Fact]
    public void ConcurrentLeaseAndLastRelease_SameHandle_LeasesIntactTileOrRefuses()
    {
        var store = TileStore.CreateForTests(2L * 1024 * 1024 * 1024);
        var ct = TestContext.Current.CancellationToken;
        const int Iterations = 4000;

        int handle = 0;
        byte sentinel = 0;
        byte[]? rented = null;
        TileReadLease? lease = null;
        System.Exception? readerError = null;
        int leasesWon = 0,
            refusals = 0;
        System.Exception? failure = null;

        // Two long-lived racers meeting at a barrier per iteration. The reader spins a sweeping
        // number of times before leasing so its start walks across the releaser's reclaim in small
        // steps, scanning the window instead of waiting for the scheduler to land in it by chance.
        var gate = new Barrier(3);
        void Reader()
        {
            for (int i = 0; i < Iterations; i++)
            {
                gate.SignalAndWait(ct);
                Thread.SpinWait(i % 48);
                try
                {
                    lease = store.Pool.Lease(handle);
                }
                catch (InvalidOperationException)
                {
                    lease = null; // lost the race; the tile has no owner left. The legal refusal.
                }
                catch (System.Exception ex)
                {
                    lease = null;
                    readerError = ex;
                }
                gate.SignalAndWait(ct);
            }
        }
        void Releaser()
        {
            for (int i = 0; i < Iterations; i++)
            {
                gate.SignalAndWait(ct);
                store.Pool.Release(TileRef.Buffer(handle)); // the tile's last owning ref
                gate.SignalAndWait(ct);
            }
        }

        var reader = new Thread(Reader) { IsBackground = true };
        var releaser = new Thread(Releaser) { IsBackground = true };
        reader.Start();
        releaser.Start();

        for (int i = 0; i < Iterations; i++)
        {
            var (h, buffer) = store.Pool.Rent(TileFormat.Alpha8);
            handle = h;
            sentinel = (byte)(1 + (i % 250));
            buffer.Data!.AsSpan().Fill(sentinel);
            rented = buffer.Data!; // the array a mid-read reader would be holding
            lease = null;
            readerError = null;

            gate.SignalAndWait(ct); // both racers go
            gate.SignalAndWait(ct); // both racers parked again; safe to inspect

            if (failure is not null)
                continue; // keep signalling so the racers can finish and be joined
            if (readerError is not null)
            {
                failure = readerError; // pre-fix: NRE out of Unspill (tests have no Scratch)
                continue;
            }
            if (lease is null)
            {
                refusals++;
                continue;
            }

            leasesWon++;
            // The pin beat the release, so the reader owns this array exclusively until it unpins.
            // Length and array identity carry the assertion; a bare loop over Pixels would not,
            // since a zero-length span iterates zero times and passes without reading anything.
            if (lease.Pixels.Length != TileFormat.Alpha8.BytesPerTile)
            {
                failure = new InvalidOperationException($"iter {i}: leased a reclaimed buffer");
                continue;
            }
            var (otherHandle, other) = store.Pool.Rent(TileFormat.Alpha8);
            if (ReferenceEquals(rented, other.Data))
                failure = new InvalidOperationException($"iter {i}: leased array re-rented to another tile");
            other.Data!.AsSpan().Fill((byte)~sentinel);
            foreach (byte b in lease.Pixels)
                if (b != sentinel)
                {
                    failure = new InvalidOperationException($"iter {i}: read {b}, want {sentinel}");
                    break;
                }
            lease.Dispose();
            store.Pool.Release(TileRef.Buffer(otherHandle));
        }

        reader.Join();
        releaser.Join();

        Assert.Null(failure);
        // Both outcomes must actually occur, or the sweep never straddled the race at all.
        Assert.NotEqual(0, leasesWon);
        Assert.NotEqual(0, refusals);
        Assert.Equal(0, store.Pool.ResidentBytes); // every deferred reclaim ran exactly once
    }

    [Fact]
    public void UniformRefs_AreRefcountNoOps()
    {
        var store = TileStore.CreateForTests(512L * 1024 * 1024);
        store.Pool.AddRef(TileRef.Transparent); // must not throw
        store.Pool.Release(TileRef.InlineUniform(0xFF00FF00ul));
        Assert.Equal(0, store.Pool.ResidentBytes);
    }

    [Fact]
    public void Pool_ConcurrentRentAcrossResize_DistinctHandlesAndBalances()
    {
        var store = TileStore.CreateForTests(budgetBytes: 8L * 1024 * 1024 * 1024);
        var handles = new ConcurrentBag<int>();

        // 1500 > the initial 1024 slot capacity forces Array.Resize under concurrency.
        Parallel.For(
            0,
            1500,
            _ =>
            {
                var (h, _) = store.Pool.Rent(TileFormat.Alpha8);
                handles.Add(h);
            }
        );

        Assert.Equal(1500, handles.Count);
        Assert.Equal(1500, handles.Distinct().Count());
        foreach (int h in handles)
            Assert.NotNull(store.Pool.Get(h));

        Parallel.ForEach(handles, h => store.Pool.Release(TileRef.Buffer(h)));
        Assert.Equal(0, store.Pool.ResidentBytes);
    }

    [Fact]
    public void ReleasedTiles_DoNotKeepTheirArraysForever()
    {
        var store = TileStore.CreateForTests(MemoryManager.MinimumBudgetBytes);
        var arrays = RentAndRelease(store, 400, TileFormat.Bgra8);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long kept = arrays.Count(a => a.IsAlive) * (long)TileFormat.Bgra8.BytesPerTile;
        Assert.True(kept <= MemoryManager.MinimumBudgetBytes / 8, $"{kept} bytes are still held");
    }

    [Fact]
    public void ArraysOfAnotherFormat_GoWhenTheBudgetIsNeeded()
    {
        var store = TileStore.CreateForTests(MemoryManager.MinimumBudgetBytes);
        var arrays = RentAndRelease(store, 40, TileFormat.Bgra8);
        for (int i = 0; i < MemoryManager.MinimumBudgetBytes / TileFormat.Bgra16.BytesPerTile; i++)
            store.Pool.Rent(TileFormat.Bgra16);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.DoesNotContain(arrays, a => a.IsAlive);
        GC.KeepAlive(store);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static List<WeakReference> RentAndRelease(TileStore store, int count, TileFormat format)
    {
        var handles = new List<int>();
        var arrays = new List<WeakReference>();
        for (int i = 0; i < count; i++)
        {
            var (handle, buffer) = store.Pool.Rent(format);
            handles.Add(handle);
            arrays.Add(new WeakReference(buffer.Data));
        }
        foreach (int handle in handles)
            store.Pool.Release(TileRef.Buffer(handle));
        return arrays;
    }
}
