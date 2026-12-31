using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Memory;

// ScratchFile.Spill reads VerificationHooks' process-global fault state; sharing the
// "VerificationHooks" collection with ScratchFileTests/DiagnosticsTests serializes them
// so a concurrently injected fault can't leak into these tests (or vice versa).
[Collection("VerificationHooks")]
public sealed class EvictionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("darkraise-imaging-test-").FullName;
    private readonly List<ScratchFile> _scratches = new();

    public void Dispose()
    {
        // ScratchFile opens its backing file with FileShare.None + DeleteOnClose, so it must be
        // disposed before the temp directory can be removed on Windows.
        foreach (var scratch in _scratches)
            scratch.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private TileStore StoreWithScratch(string dir, long budget)
    {
        var store = TileStore.CreateForTests(budget);
        var scratch = new ScratchFile(dir, "evict-test", store.Memory, ImagingProcess.DefaultApplicationName);
        _scratches.Add(scratch);
        store.Pool.Scratch = scratch;
        return store;
    }

    [Fact]
    public void OverBudgetAllocation_SpillsUnpinnedSealedBuffers_NeverOOMs()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes); // 256 MiB floor
        // Rent + Seal Bgra16 tiles (512 KiB each). Sealing each immediately makes it spillable for
        // the NEXT Rent's EnsureBudget. 700 x 512 KiB = 350 MiB > 256 MiB → the clock LRU must spill.
        for (int i = 0; i < 700; i++)
        {
            var (_, buf) = store.Pool.Rent(TileFormat.Bgra16);
            buf.Data![0] = 1;
            buf.Seal();
        }
        Assert.True(store.Memory.Status.ScratchBytes > 0); // spilling happened, never OOM
        Assert.True(store.Pool.ResidentBytes <= MemoryManager.MinimumBudgetBytes * 11 / 10);
    }

    [Fact]
    public void SpilledTile_ReadsBackTransparently_WithContentIntact()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        var handles = new List<int>();
        for (int i = 0; i < 700; i++)
        {
            var (h, buf) = store.Pool.Rent(TileFormat.Bgra16);
            buf.Data![0] = (byte)i;
            buf.Data![1] = (byte)(i >> 8);
            buf.Seal();
            handles.Add(h);
        }
        // Find any tile the clock LRU actually spilled (Data == null), then lease it to force un-spill.
        int idx = handles.FindIndex(h => store.Pool.Get(h).Data is null);
        Assert.True(idx >= 0, "at least one sealed tile should have spilled under budget pressure");
        using var lease = store.Pool.Lease(handles[idx]); // Data is null → Unspill (ReadBack from scratch)
        Assert.Equal((byte)idx, lease.Pixels[0]); // content survived spill → un-spill
        Assert.Equal((byte)(idx >> 8), lease.Pixels[1]);
    }

    [Fact]
    public void PinnedBuffers_AreNeverSpilled()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        var (handle, buffer) = store.Pool.Rent(TileFormat.Bgra16);
        buffer.Seal();
        using var pin = store.Pool.Lease(handle);
        ((IEvictionHandler)store.Pool).TrySpill(long.MaxValue);
        Assert.NotNull(buffer.Data); // still resident
    }

    [Fact]
    public void RegenerableBuffers_AreNeverSpilled_OnlyPlainTilesSpill()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        // Two fresh, sealed, unpinned tiles of the same format. Fresh buffers carry no second-chance
        // (Rent does not Touch), so a single spill walk reaches both without a reprieve.
        var (_, plain) = store.Pool.Rent(TileFormat.Bgra16);
        plain.Seal();
        var (_, composite) = store.Pool.Rent(TileFormat.Bgra16);
        composite.Seal();
        composite.Regenerable = true; // marks it as DerivedData, like a Compositor-rented composite

        long reclaimed = ((IEvictionHandler)store.Pool).TrySpill(long.MaxValue);

        Assert.NotNull(composite.Data); // regenerable stays resident: never written to scratch
        Assert.Null(plain.Data); // plain layer tile was spilled to scratch
        Assert.Equal(TileFormat.Bgra16.BytesPerTile, reclaimed); // exactly one tile reclaimed
    }

    [Fact]
    public void FrozenSpill_MakesTrySpillYieldZero()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        var (_, buffer) = store.Pool.Rent(TileFormat.Bgra16);
        buffer.Seal();
        store.Memory.FreezeSpill();
        Assert.Equal(0, ((IEvictionHandler)store.Pool).TrySpill(long.MaxValue));
        Assert.NotNull(buffer.Data);
    }

    [Fact]
    public void ConcurrentRentSealRelease_UnderSpillPressure_BalancesAccounting()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        // Many buffers live at once → other threads' Rents trigger TrySpill concurrently with
        // this thread's Release. A double-credit or orphaned scratch slot from that race would
        // leave residual resident/scratch bytes.
        Parallel.For(
            0,
            4000,
            _ =>
            {
                var (h, buf) = store.Pool.Rent(TileFormat.Bgra16);
                buf.Data![0] = 1;
                buf.Seal();
                store.Pool.Release(TileRef.Buffer(h));
            }
        );
        Assert.Equal(0, store.Pool.ResidentBytes);
        Assert.Equal(0, store.Memory.Status.ScratchBytes);
    }

    [Fact]
    public void ATileThatCannotGrowTheScratchFile_StaysResident_AndTheRentGoesOn()
    {
        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.grow=112:1" });
        try
        {
            var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
            for (int i = 0; i < 520; i++)
                store.Pool.Rent(TileFormat.Bgra16).Buffer.Seal();

            Assert.True(store.Memory.SpillFrozen);
            Assert.Equal(520L * TileFormat.Bgra16.BytesPerTile, store.Pool.ResidentBytes);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
        }
    }

    [Fact]
    public void ALeaseTakenWhileItsTileIsSpilled_KeepsTheTile()
    {
        var store = StoreWithScratch(_dir, MemoryManager.MinimumBudgetBytes);
        using var start = new Barrier(2);
        const int Rounds = 3000;
        var handles = new int[Rounds];
        for (int i = 0; i < Rounds; i++)
            handles[i] = -1;
        var spiller = Task.Run(
            () =>
            {
                for (int i = 0; i < Rounds; i++)
                {
                    var (handle, buffer) = store.Pool.Rent(TileFormat.Bgra16);
                    buffer.Data!.AsSpan().Fill((byte)i);
                    buffer.Seal();
                    Volatile.Write(ref handles[i], handle);
                    start.SignalAndWait();
                    store.Pool.TrySpillBuffer(handle);
                    start.SignalAndWait();
                    store.Pool.Release(TileRef.Buffer(handle));
                }
            },
            TestContext.Current.CancellationToken
        );
        int lost = 0;
        for (int i = 0; i < Rounds; i++)
        {
            start.SignalAndWait();
            Thread.SpinWait(i % 400);
            using (var lease = store.Pool.Lease(Volatile.Read(ref handles[i])))
            {
                start.SignalAndWait();
                try
                {
                    if (lease.Pixels.ContainsAnyExcept((byte)i))
                        lost++;
                }
                catch (InvalidOperationException)
                {
                    lost++;
                }
            }
        }
        spiller.GetAwaiter().GetResult();
        Assert.Equal(0, lost);
        Assert.Equal(0, store.Pool.ResidentBytes);
        Assert.Equal(0, store.Memory.Status.ScratchBytes);
    }
}
