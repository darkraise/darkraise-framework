using System.Collections.Concurrent;

namespace Darkraise.Imaging.Scheduling;

internal sealed class WorkerPool : IDisposable
{
    private readonly record struct Entry(IEngineJob Job, CancellationToken Ct);

    private readonly ConcurrentQueue<Entry>[] _lanes = [new(), new(), new()]; // Interactive, Refine, Background
    private readonly SemaphoreSlim _work = new(0);
    private readonly Lock _gate = new(); // orders every enqueue against Dispose, so no job slips in after the queues are emptied
    private readonly Thread[] _threads;
    private volatile bool _disposed;

    public int ThreadCount => _threads.Length;

    public WorkerPool(int threadCount, string applicationName)
    {
        _threads = new Thread[threadCount];
        for (int i = 0; i < threadCount; i++)
        {
            _threads[i] = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = ApplicationPaths.WorkerThreadName(applicationName, i),
            };
            _threads[i].Start();
        }
    }

    public void Enqueue(IEngineJob job, CancellationToken ct = default)
    {
        bool queued = TryEnqueue(new Entry(job, ct));
        ObjectDisposedException.ThrowIf(!queued, this);
    }

    private bool TryEnqueue(Entry entry)
    {
        lock (_gate)
        {
            if (_disposed)
                return false;
            _lanes[(int)entry.Job.Lane].Enqueue(entry);
            _work.Release();
            return true;
        }
    }

    public bool HasQueuedWork(JobLane lane) => !_lanes[(int)lane].IsEmpty;

    private void WorkerLoop()
    {
        while (!_disposed)
        {
            try
            {
                _work.Wait();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            if (_disposed)
                return;
            for (int lane = 0; lane < _lanes.Length; lane++) // always drain interactive first
            {
                if (!_lanes[lane].TryDequeue(out var entry))
                    continue;
                if (entry.Ct.IsCancellationRequested)
                    break; // skipped, never run
                bool finished;
                try
                {
                    finished = entry.Job.RunSlice(new EngineJobContext(this, entry.Job.Lane, entry.Ct));
                }
                catch (OperationCanceledException)
                {
                    finished = true;
                }
                catch (Exception)
                {
                    finished = true; /* engine event/job faults are logged, scheduler continues (doc 01 §Error handling; NFR-09 logging lands Stage 6) */
                }
                if (!finished && !TryEnqueue(entry))
                    Abandon(entry.Job);
                break;
            }
        }
    }

    private static void Abandon(IEngineJob job)
    {
        try
        {
            job.Abandon(new ObjectDisposedException(nameof(EngineRuntime), "The engine was disposed before this work ran."));
        }
        catch (Exception)
        {
            // as for a job's own fault: the jobs behind it still have to be told
        }
    }

    // Jobs already running are waited for, up to a limit; jobs still queued are abandoned rather than run, and before that
    // wait, so whoever awaits one learns it at once.
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _work.Release(_threads.Length);
        }
        foreach (var lane in _lanes)
            while (lane.TryDequeue(out var entry))
                Abandon(entry.Job);
        foreach (var t in _threads)
            t.Join(TimeSpan.FromSeconds(5));
        _work.Dispose();
    }
}
