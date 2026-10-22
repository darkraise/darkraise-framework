using System.Runtime.ExceptionServices;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Helper threads for one coarse build. The build runs inside a tile render's Parallel.For while every other
/// worker of that loop waits on the coarse lock, so those workers hold the thread pool's threads and a nested
/// Parallel.For would find none free; the helpers here are dedicated instead. Every body handed to
/// <see cref="For"/> touches disjoint elements, so the result is the serial result whatever the schedule.
/// </summary>
internal sealed class CoarseTeam : IDisposable
{
    private readonly Thread[] _helpers;
    private readonly SemaphoreSlim _wake = new(0);
    private volatile Job? _job;
    private volatile bool _disposed;

    internal CoarseTeam(int helpers)
    {
        _helpers = new Thread[helpers];
        for (int i = 0; i < helpers; i++)
        {
            _helpers[i] = new Thread(Help) { IsBackground = true, Name = "Darkraise.CoarseBuild" };
            _helpers[i].Start();
        }
    }

    private int Workers => _helpers.Length + 1;

    internal int JobsForTests { get; private set; }

    internal int LiveHelpersForTests => _helpers.Count(h => h.IsAlive);

    /// <summary>A team of one helper per core beyond the calling thread, or null on a single-core machine.</summary>
    internal static CoarseTeam? Create()
    {
        int helpers = Environment.ProcessorCount - 1;
        return helpers < 1 ? null : new CoarseTeam(helpers);
    }

    /// <summary>Runs <paramref name="range"/> over [0, <paramref name="count"/>) split into chunks, on the team
    /// and the calling thread, and returns when every chunk is done. Without a team it is one call over the
    /// whole range. A failure in a chunk is rethrown here after the rest have stopped taking new chunks.</summary>
    internal static void For(CoarseTeam? team, int count, Action<int, int> range)
    {
        if (count <= 0)
            return;
        if (team is null || count < 2)
        {
            range(0, count);
            return;
        }
        team.Run(count, range);
    }

    private void Run(int count, Action<int, int> range)
    {
        JobsForTests++;
        int chunk = Math.Max(1, (count + Workers * 4 - 1) / (Workers * 4));
        var job = new Job(count, chunk, range);
        _job = job;
        _wake.Release(_helpers.Length);
        using (job)
        {
            job.Work();
            job.Wait();
        }
    }

    // A helper that wakes after its job finished finds the claim counter spent and does nothing, so the
    // caller never waits for a helper that was slow to start.
    private void Help()
    {
        while (true)
        {
            _wake.Wait();
            if (_disposed)
                return;
            _job?.Work();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _wake.Release(_helpers.Length);
        foreach (var helper in _helpers)
            helper.Join();
        _wake.Dispose();
    }

    private sealed class Job(int count, int chunk, Action<int, int> range) : IDisposable
    {
        private readonly ManualResetEventSlim _done = new(false);
        private int _next;
        private int _pending = (count + chunk - 1) / chunk;
        private Exception? _failure;

        internal void Work()
        {
            while (true)
            {
                int from = Interlocked.Add(ref _next, chunk) - chunk;
                if (from < 0 || from >= count)
                    return;
                try
                {
                    if (Volatile.Read(ref _failure) is null)
                        range(from, Math.Min(count, from + chunk));
                }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref _failure, e, null);
                }
                if (Interlocked.Decrement(ref _pending) == 0)
                    _done.Set();
            }
        }

        public void Dispose() => _done.Dispose();

        internal void Wait()
        {
            _done.Wait();
            if (_failure is { } failure)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
