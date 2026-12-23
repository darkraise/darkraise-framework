using System.Runtime.ExceptionServices;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Runs bands on several threads and delivers them in order. A band is taken by a worker that is already running and
// delivered by the same one, so the lowest band never waits for a thread; a worker that is ahead waits with its band, so no
// more bands exist than workers. The first failure stops everyone and reaches the caller as it was thrown.
internal sealed class BandRunner(int bands, CancellationToken cancellationToken)
{
    private readonly object _gate = new();
    private int _next;
    private int _delivered;
    private volatile ExceptionDispatchInfo? _failure;

    // Compute returns false when it left early because the run has stopped.
    public void Run<TWorker>(IReadOnlyList<TWorker> workers, Func<TWorker, int, bool> compute, Action<TWorker, int> deliver)
    {
        if (workers.Count == 1)
        {
            Work(workers[0], compute, deliver);
        }
        else
        {
            Parallel.For(
                0,
                workers.Count,
                new ParallelOptions { MaxDegreeOfParallelism = workers.Count },
                index => Work(workers[index], compute, deliver)
            );
        }

        _failure?.Throw();
    }

    // False once another worker has failed; the token's cancellation throws. A worker calls this at least once per tile.
    public bool Continue()
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _failure is null;
    }

    // Waits until the condition, which another worker's Change makes true, holds; false when the run has stopped.
    public bool Wait(Func<bool> condition)
    {
        lock (_gate)
        {
            while (_failure is null && !condition())
                Monitor.Wait(_gate);
        }

        return _failure is null;
    }

    public void Change(Action change)
    {
        lock (_gate)
        {
            change();
            Monitor.PulseAll(_gate);
        }
    }

    private void Work<TWorker>(TWorker worker, Func<TWorker, int, bool> compute, Action<TWorker, int> deliver)
    {
        try
        {
            while (Continue())
            {
                int band = Interlocked.Increment(ref _next) - 1;
                if (band >= bands || !compute(worker, band) || !Wait(() => _delivered == band))
                    return;

                cancellationToken.ThrowIfCancellationRequested();
                deliver(worker, band);
                Change(() => _delivered++);
            }
        }
        catch (Exception exception)
        {
            Change(() => _failure ??= ExceptionDispatchInfo.Capture(exception));
        }
    }
}
