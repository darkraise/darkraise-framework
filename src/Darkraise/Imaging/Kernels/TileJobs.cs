using System.Collections.Concurrent;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Kernels;

internal delegate void TileKernelAction(TileIndex tile, CancellationToken ct);

internal readonly record struct TileJobOptions(JobLane Lane = JobLane.Background, int? WorkerOverride = null);

internal static class TileJobs
{
    private static WorkerPool? s_pool;

    internal static void ConfigurePool(WorkerPool pool) => s_pool = pool;

    public static void ForEachTile(
        RectI region,
        TileFormat format,
        TileKernelAction action,
        in TileJobOptions options,
        CancellationToken ct
    ) =>
        ForEachTile(
            s_pool ?? throw new InvalidOperationException("EngineRuntime not created."),
            region,
            format,
            action,
            options,
            ct
        );

    internal static void ForEachTile(
        WorkerPool pool,
        RectI region,
        TileFormat format,
        TileKernelAction action,
        in TileJobOptions options,
        CancellationToken ct
    )
    {
        var tiles = TileMath.TilesCovering(region);
        if (tiles.Length == 0)
            return;
        ct.ThrowIfCancellationRequested();
        int fanOut = Math.Min(options.WorkerOverride ?? pool.ThreadCount, tiles.Length);
        int next = -1;
        var errors = new ConcurrentQueue<Exception>();
        using var done = new CountdownEvent(fanOut);

        for (int w = 0; w < fanOut; w++)
        {
            pool.Enqueue(
                EngineJob.Sliced(
                    options.Lane,
                    ctx =>
                    {
                        // Work stealing via a shared atomic cursor: each worker grabs the next
                        // unclaimed tile, so load balances regardless of per-tile cost (doc 01).
                        while (true)
                        {
                            if (ctx.ShouldYield)
                                return false; // between-tiles preemption, requeued
                            int i = Interlocked.Increment(ref next);
                            if (i >= tiles.Length)
                            {
                                done.Signal();
                                return true;
                            }
                            try
                            {
                                ct.ThrowIfCancellationRequested(); // per-tile checkpoint (doc 00)
                                action(tiles[i], ct);
                            }
                            catch (Exception ex)
                            {
                                errors.Enqueue(ex);
                                Interlocked.Exchange(ref next, tiles.Length); // drain remaining claims
                                done.Signal();
                                return true;
                            }
                        }
                    },
                    reason =>
                    {
                        errors.Enqueue(reason);
                        done.Signal();
                    }
                ),
                // Enqueue with None: the pool cancel-skips a cancelled entry without signaling,
                // so a cancelled ct here would drop a slice and hang done.Wait forever. Cancellation
                // is honored by the per-tile ct.ThrowIfCancellationRequested() inside the slice.
                CancellationToken.None
            );
        }
        done.Wait(CancellationToken.None); // caller is an engine worker or test thread
        if (errors.TryDequeue(out var first))
            throw first is OperationCanceledException ? first : new AggregateException(errors.Prepend(first));
        ct.ThrowIfCancellationRequested();
    }
}
