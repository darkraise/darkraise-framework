using System.Collections.Concurrent;

namespace Darkraise.Imaging.Scheduling;

internal sealed class WorkerPool : IDisposable
{
    private readonly record struct Entry(IEngineJob Job, CancellationToken Ct);

    private readonly ConcurrentQueue<Entry>[] _lanes = [new(), new(), new()]; // Interactive, Refine, Background
    private readonly SemaphoreSlim _work = new(0);
    private readonly Thread[] _threads;
    private volatile bool _disposed;

    public int ThreadCount => _threads.Length;

    public WorkerPool(int threadCount, string applicationName = ImagingProcess.DefaultApplicationName)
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lanes[(int)job.Lane].Enqueue(new Entry(job, ct));
        _work.Release();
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
                if (!finished)
                {
                    _lanes[lane].Enqueue(entry);
                    _work.Release();
                }
                break;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        for (int i = 0; i < _threads.Length; i++)
            _work.Release();
        foreach (var t in _threads)
            t.Join(TimeSpan.FromSeconds(5));
        _work.Dispose();
    }
}
