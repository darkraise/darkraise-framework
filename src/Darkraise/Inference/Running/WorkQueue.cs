namespace Darkraise.Inference.Running;

/// <summary>
/// Runs a model on a thread of its own. It takes the texts of all calls that wait, sorts them by length and cuts batches of
/// them, so calls that come at the same time share the work. Nothing waits for company: the first text runs at once.
/// </summary>
/// <typeparam name="TRequest">A text with what is wanted of it.</typeparam>
/// <typeparam name="TResult">What the model made of it.</typeparam>
internal abstract class WorkQueue<TRequest, TResult> : IDisposable
    where TRequest : class
    where TResult : class
{
    private readonly Func<IReadOnlyList<TRequest>, CancellationToken, TResult?[]> _run;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<Job> _new = [];
    private long _count;
    private bool _isDisposed;

    /// <param name="run">
    /// Computes texts together, and gives null for one that was dropped because its caller gave up. It is only called on the thread
    /// of the queue.
    /// </param>
    protected WorkQueue(Func<IReadOnlyList<TRequest>, CancellationToken, TResult?[]> run)
    {
        _run = run;
        _thread = new Thread(Work) { IsBackground = true, Name = "Darkraise inference" };
        _thread.Start();
    }

    /// <summary>The tokens of a text.</summary>
    protected abstract int LengthOf(TRequest request);

    /// <summary>What ends the work on a text.</summary>
    protected abstract CancellationToken TokenOf(TRequest request);

    /// <summary>How many of the texts fit into one batch, counted from the first one; at least 1.</summary>
    /// <param name="requests">The texts that wait, from the longest to the shortest.</param>
    protected abstract int CountBatch(IEnumerable<TRequest> requests);

    /// <summary>
    /// The result of a text whose batch ended with an exception of the model; null throws it to the caller.
    /// </summary>
    protected virtual TResult? ResultOf(Exception failure) => null;

    /// <summary>Adds texts that were checked. Each task ends when its text is done.</summary>
    protected Task<TResult>[] Enqueue(IReadOnlyList<TRequest> requests)
    {
        Job[] jobs = [.. requests.Select(request => new Job(request, LengthOf(request), TokenOf(request)))];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            foreach (Job job in jobs)
                job.Number = _count++;
            _new.AddRange(jobs);
            Monitor.Pulse(_gate);
        }

        foreach (Job job in jobs)
            job.WatchCancellation();
        return Array.ConvertAll(jobs, job => job.Task);
    }

    /// <summary>
    /// Ends the running batch at its next step and waits for that. Every text that is not done ends with an
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            Monitor.Pulse(_gate);
        }

        _stop.Cancel();
        _thread.Join();
        _stop.Dispose();
    }

    private void Work()
    {
        // From the longest to the shortest.
        List<Job> waiting = [];
        while (true)
        {
            lock (_gate)
            {
                while (!_isDisposed && waiting.Count == 0 && _new.Count == 0)
                    Monitor.Wait(_gate);
                if (_new.Count > 0)
                {
                    waiting.AddRange(_new);
                    _new.Clear();
                    waiting.Sort(
                        static (a, b) =>
                            b.Length.CompareTo(a.Length) is not 0 and int order ? order : a.Number.CompareTo(b.Number)
                    );
                }

                if (_isDisposed)
                    break;
            }

            waiting.RemoveAll(job => job.Task.IsCompleted);
            if (waiting.Count > 0)
                Run(TakeBatch(waiting));
        }

        foreach (Job job in waiting)
            job.Fail(new ObjectDisposedException(GetType().Name));
    }

    private void Run(List<Job> batch)
    {
        try
        {
            TResult?[] results = _run([.. batch.Select(job => job.Request)], _stop.Token);
            for (int i = 0; i < batch.Count; i++)
                batch[i].Finish(results[i]);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            foreach (Job job in batch)
                job.Fail(new ObjectDisposedException(GetType().Name));
        }
        catch (Exception e) when (ResultOf(e) is { } result)
        {
            foreach (Job job in batch)
                job.Finish(result);
        }
        // The thread has to go on, whatever went wrong with this batch.
        catch (Exception e)
        {
            foreach (Job job in batch)
                job.Fail(e);
        }
    }

    // Texts of about the same length go together. The batch with the text that has waited longest is the next one, so none waits
    // for ever while others come.
    private List<Job> TakeBatch(List<Job> waiting)
    {
        int oldest = 0;
        for (int i = 1; i < waiting.Count; i++)
        {
            if (waiting[i].Number < waiting[oldest].Number)
                oldest = i;
        }

        int start = 0,
            end = 0;
        while (end <= oldest)
        {
            start = end;
            end += CountBatch(waiting.Skip(start).Select(job => job.Request));
        }

        List<Job> batch = waiting.GetRange(start, end - start);
        waiting.RemoveRange(start, end - start);
        return batch;
    }

    private sealed class Job(TRequest request, int length, CancellationToken token)
    {
        // A caller's code never runs on the thread of the queue.
        private readonly TaskCompletionSource<TResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenRegistration _registration;

        internal TRequest Request { get; } = request;

        internal int Length => length;

        /// <summary>Its place among all texts that ever came.</summary>
        internal long Number { get; set; }

        internal Task<TResult> Task => _result.Task;

        internal void WatchCancellation()
        {
            if (!token.CanBeCanceled)
                return;
            _registration = token.UnsafeRegister(static (job, token) => ((Job)job!)._result.TrySetCanceled(token), this);
            _ = Task.ContinueWith(
                static (_, job) => ((Job)job!)._registration.Dispose(),
                this,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        /// <param name="result">Null for a text that was dropped because its caller gave up.</param>
        internal void Finish(TResult? result)
        {
            if (result is null)
                _result.TrySetCanceled(token);
            else
                _result.TrySetResult(result);
        }

        internal void Fail(Exception reason) => _result.TrySetException(reason);
    }
}
