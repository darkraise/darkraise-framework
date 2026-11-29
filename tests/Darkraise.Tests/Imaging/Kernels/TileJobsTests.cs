using System.Collections.Concurrent;
using System.Security.Cryptography;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;
using Xunit;

namespace Darkraise.Imaging.Tests.Kernels;

public sealed class TileJobsTests
{
    [Fact]
    public void ForEachTile_VisitsEveryCoveredTileExactlyOnce()
    {
        using var pool = new WorkerPool(4, ImagingProcess.DefaultApplicationName);
        var visits = new ConcurrentDictionary<TileIndex, int>();
        TileJobs.ForEachTile(
            pool,
            new RectI(0, 0, 1024, 768),
            TileFormat.Bgra8,
            (tile, _) => visits.AddOrUpdate(tile, 1, (_, n) => n + 1),
            new TileJobOptions(),
            CancellationToken.None
        );
        Assert.Equal(4 * 3, visits.Count);
        Assert.All(visits.Values, n => Assert.Equal(1, n));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void Output_IsIdenticalAcrossWorkerCounts(int workers)
    {
        // Deterministic per-tile output into disjoint regions → hash must not depend on thread count.
        using var pool = new WorkerPool(workers, ImagingProcess.DefaultApplicationName);
        var output = new byte[16 * 16]; // one byte per tile of a 4096² region
        TileJobs.ForEachTile(
            pool,
            new RectI(0, 0, 4096, 4096),
            TileFormat.Bgra8,
            (tile, _) => output[tile.Y * 16 + tile.X] = (byte)(tile.X * 31 + tile.Y),
            new TileJobOptions(),
            CancellationToken.None
        );
        var hash = Convert.ToHexString(SHA256.HashData(output));
        Assert.Equal("thread-count-invariant", RecordOnce(hash)); // see helper below
    }

    private static string? s_firstHash;

    private static string RecordOnce(string hash)
    {
        var first = Interlocked.CompareExchange(ref s_firstHash, hash, null) ?? hash;
        return first == hash ? "thread-count-invariant" : $"divergent: {first} vs {hash}";
    }

    [Fact]
    public void Cancellation_StopsAtTileGranularityWithOce()
    {
        using var pool = new WorkerPool(2, ImagingProcess.DefaultApplicationName);
        using var cts = new CancellationTokenSource();
        int processed = 0;
        Assert.Throws<OperationCanceledException>(() =>
            TileJobs.ForEachTile(
                pool,
                new RectI(0, 0, 8192, 8192),
                TileFormat.Bgra8,
                (tile, ct) =>
                {
                    if (Interlocked.Increment(ref processed) == 10)
                        cts.Cancel();
                    ct.ThrowIfCancellationRequested();
                },
                new TileJobOptions(),
                cts.Token
            )
        );
        Assert.True(processed < 32 * 32); // did not run the whole region
    }

    // The bounded run.Wait below IS the hang-guard: a regression makes ForEachTile block forever,
    // and this fails at 5s instead of hanging the whole run. xUnit1031 (blocking task op) is a false
    // positive here — run is a Task.Run on the thread pool, not sync-over-async, so no deadlock — and
    // the bool return is needed for the diagnostic assert. xUnit1051 would push the cancelled job
    // token into the call under test, changing what it exercises (same rationale as WorkerPoolTests).
#pragma warning disable xUnit1031, xUnit1051
    [Trait("Category", "Timing")]
    [Fact]
    public void PreCancelledToken_ThrowsOceWithoutHanging()
    {
        using var pool = new WorkerPool(2, ImagingProcess.DefaultApplicationName);
        using var cts = new CancellationTokenSource();
        cts.Cancel(); // cancelled BEFORE the call
        var run = Task.Run(() =>
            Assert.Throws<OperationCanceledException>(() =>
                TileJobs.ForEachTile(
                    pool,
                    new RectI(0, 0, 4096, 4096),
                    TileFormat.Bgra8,
                    (tile, ct) => ct.ThrowIfCancellationRequested(),
                    new TileJobOptions(),
                    cts.Token
                )
            )
        );
        Assert.True(run.Wait(TimeSpan.FromSeconds(5)), "ForEachTile hung on a pre-cancelled token");
    }
#pragma warning restore xUnit1031, xUnit1051
}
