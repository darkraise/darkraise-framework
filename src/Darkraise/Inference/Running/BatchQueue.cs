namespace Darkraise.Inference.Running;

/// <summary>
/// Runs searches on a thread of its own. It takes the texts of all calls that wait, sorts them by length and cuts batches of
/// them, so calls that come at the same time share the work. Nothing waits for company: the first text runs at once.
/// </summary>
internal sealed class BatchQueue : IDisposable
{
    private readonly Func<IReadOnlyList<SearchRequest>, CancellationToken, SearchResult?[]> _run;
    private readonly SearchSizes _sizes;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<Job> _new = [];
    private long _count;
    private bool _isDisposed;

    /// <param name="run">Translates texts together. It is only called on the thread of the queue.</param>
    /// <param name="sizes">What a batch can hold.</param>
    internal BatchQueue(Func<IReadOnlyList<SearchRequest>, CancellationToken, SearchResult?[]> run, SearchSizes sizes)
    {
        _run = run;
        _sizes = sizes;
        _thread = new Thread(Work) { IsBackground = true, Name = "Darkraise inference" };
        _thread.Start();
    }

    /// <summary>Adds texts. Each task ends when its text is done, with a result also when the model failed.</summary>
    /// <exception cref="ArgumentException">A text is empty or too long, or its limit is.</exception>
    internal Task<SearchResult>[] Add(IReadOnlyList<SearchRequest> requests)
    {
        foreach (SearchRequest request in requests)
        {
            if (request.Source.Length == 0 || request.Source.Length > _sizes.Positions)
                throw new ArgumentException(
                    $"The text has {request.Source.Length} tokens, and the model takes 1 to {_sizes.Positions}.",
                    nameof(requests)
                );
            if (request.Limit < 1 || request.Limit > _sizes.MostTokens)
                throw new ArgumentException(
                    $"The limit is {request.Limit} tokens, and has to be from 1 to {_sizes.MostTokens}.",
                    nameof(requests)
                );
        }

        Job[] jobs = [.. requests.Select(request => new Job(request))];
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
            job.Fail(new ObjectDisposedException(nameof(BatchQueue)));
    }

    private void Run(List<Job> batch)
    {
        try
        {
            SearchResult?[] results = _run([.. batch.Select(job => job.Request)], _stop.Token);
            for (int i = 0; i < batch.Count; i++)
                batch[i].Finish(results[i]);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            foreach (Job job in batch)
                job.Fail(new ObjectDisposedException(nameof(BatchQueue)));
        }
        catch (Exception e) when (e is NotFiniteNumberException or ComputeDeviceException)
        {
            foreach (Job job in batch)
                job.Finish(new SearchResult([], $"The model failed: {e.Message}"));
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
            int sourceRows = 0,
                cacheRows = 0;
            for (; end < waiting.Count && end - start < SequenceModel.MostTexts; end++)
            {
                sourceRows += waiting[end].Length;
                cacheRows += waiting[end].Request.Limit * _sizes.Beams;
                if (sourceRows > _sizes.SourceRows || cacheRows > _sizes.CacheRows)
                    break;
            }
        }

        List<Job> batch = waiting.GetRange(start, end - start);
        waiting.RemoveRange(start, end - start);
        return batch;
    }

    private sealed class Job(SearchRequest request)
    {
        // A caller's code never runs on the thread of the queue.
        private readonly TaskCompletionSource<SearchResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenRegistration _registration;

        internal SearchRequest Request { get; } = request;

        internal int Length => Request.Source.Length;

        /// <summary>Its place among all texts that ever came.</summary>
        internal long Number { get; set; }

        internal Task<SearchResult> Task => _result.Task;

        internal void WatchCancellation()
        {
            CancellationToken token = Request.CancellationToken;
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
        internal void Finish(SearchResult? result)
        {
            if (result is null)
                _result.TrySetCanceled(Request.CancellationToken);
            else
                _result.TrySetResult(result);
        }

        internal void Fail(Exception reason) => _result.TrySetException(reason);
    }
}
