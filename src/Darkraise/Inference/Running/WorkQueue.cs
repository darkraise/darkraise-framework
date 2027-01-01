namespace Darkraise.Inference.Running;

/// <summary>What a model works on. While it does, it can take more of what waits.</summary>
internal interface IWork<TRequest, TResult>
    where TRequest : class
    where TResult : class
{
    /// <summary>Takes the texts that wait, in their order, up to the first one that does not fit.</summary>
    /// <param name="fits">
    /// Whether the model has room for a text, beside those for which it said so before. It always has room for one that is alone.
    /// </param>
    IReadOnlyList<WorkItem<TRequest, TResult>> Take(Func<TRequest, bool> fits);
}

/// <summary>A text that a model works on.</summary>
/// <param name="request">The text with what is wanted of it.</param>
/// <param name="token">What ends the work on it.</param>
internal sealed class WorkItem<TRequest, TResult>(TRequest request, CancellationToken token)
    where TRequest : class
    where TResult : class
{
    // A caller's code never runs on the thread of the queue.
    private readonly TaskCompletionSource<TResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenRegistration _registration;

    internal TRequest Request { get; } = request;

    internal Task<TResult> Task => _result.Task;

    internal void WatchCancellation()
    {
        if (!token.CanBeCanceled)
            return;
        _registration = token.UnsafeRegister(
            static (item, token) => ((WorkItem<TRequest, TResult>)item!)._result.TrySetCanceled(token),
            this
        );
        _ = Task.ContinueWith(
            static (_, item) => ((WorkItem<TRequest, TResult>)item!)._registration.Dispose(),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    /// <summary>Ends the text. Only the first end counts.</summary>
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

/// <summary>
/// Runs a model on a thread of its own. The texts of all calls wait in one line, the calls in the order in which they came and the
/// longest text of a call first, so that the last ones of it are short and end together. Nothing waits for company: the first text
/// runs at once, and those that come later join it.
/// </summary>
/// <typeparam name="TRequest">A text with what is wanted of it.</typeparam>
/// <typeparam name="TResult">What the model made of it.</typeparam>
internal abstract class WorkQueue<TRequest, TResult> : IDisposable, IWork<TRequest, TResult>
    where TRequest : class
    where TResult : class
{
    private readonly Action<IWork<TRequest, TResult>, CancellationToken> _run;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly Queue<WorkItem<TRequest, TResult>> _waiting = [];

    // What the model has taken and not ended. Only its thread uses it.
    private readonly List<WorkItem<TRequest, TResult>> _running = [];
    private bool _hasTaken;
    private bool _isDisposed;

    /// <param name="run">
    /// Takes texts and ends each of them, until none is left that it has taken. It is only called on the thread of the queue, when
    /// a text waits.
    /// </param>
    protected WorkQueue(Action<IWork<TRequest, TResult>, CancellationToken> run)
    {
        _run = run;
        _thread = new Thread(Work) { IsBackground = true, Name = "Darkraise inference" };
        _thread.Start();
    }

    /// <summary>The tokens of a text.</summary>
    protected abstract int LengthOf(TRequest request);

    /// <summary>What ends the work on a text.</summary>
    protected abstract CancellationToken TokenOf(TRequest request);

    /// <summary>
    /// The result of a text that the model worked on when it ended with an exception; null throws it to the caller.
    /// </summary>
    protected virtual TResult? ResultOf(Exception failure) => null;

    /// <summary>Adds texts that were checked. Each task ends when its text is done.</summary>
    protected Task<TResult>[] Enqueue(IReadOnlyList<TRequest> requests)
    {
        WorkItem<TRequest, TResult>[] items =
        [
            .. requests.Select(request => new WorkItem<TRequest, TResult>(request, TokenOf(request))),
        ];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            foreach (WorkItem<TRequest, TResult> item in items.OrderByDescending(item => LengthOf(item.Request)))
                _waiting.Enqueue(item);
            Monitor.Pulse(_gate);
        }

        foreach (WorkItem<TRequest, TResult> item in items)
            item.WatchCancellation();
        return Array.ConvertAll(items, item => item.Task);
    }

    IReadOnlyList<WorkItem<TRequest, TResult>> IWork<TRequest, TResult>.Take(Func<TRequest, bool> fits)
    {
        _hasTaken = true;
        _running.RemoveAll(item => item.Task.IsCompleted);
        int before = _running.Count;
        lock (_gate)
        {
            while (_waiting.TryPeek(out WorkItem<TRequest, TResult>? item))
            {
                if (!item.Task.IsCompleted)
                {
                    if (!fits(item.Request))
                        break;
                    _running.Add(item);
                }

                _waiting.Dequeue();
            }
        }

        return _running.GetRange(before, _running.Count - before);
    }

    /// <summary>
    /// Ends what runs at its next step and waits for that. Every text that is not done ends with an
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
        while (true)
        {
            lock (_gate)
            {
                while (!_isDisposed && _waiting.Count == 0)
                    Monitor.Wait(_gate);
                if (_isDisposed)
                    break;
            }

            _hasTaken = false;
            try
            {
                _run(this, _stop.Token);
            }
            // The thread has to go on, whatever went wrong.
            catch (Exception e)
            {
                EndAll(e);
            }
        }

        FailWaiting(new ObjectDisposedException(GetType().Name));
    }

    private void EndAll(Exception failure)
    {
        // A model that could not even start has taken nothing. Then what waits for it cannot be done.
        if (!_hasTaken)
            ((IWork<TRequest, TResult>)this).Take(_ => true);
        bool isDisposal = failure is OperationCanceledException && _stop.IsCancellationRequested;
        TResult? result = isDisposal ? null : ResultOf(failure);
        foreach (WorkItem<TRequest, TResult> item in _running)
        {
            if (result is not null)
                item.Finish(result);
            else
                item.Fail(isDisposal ? new ObjectDisposedException(GetType().Name) : failure);
        }

        _running.Clear();
    }

    private void FailWaiting(Exception reason)
    {
        foreach (WorkItem<TRequest, TResult> item in _waiting)
            item.Fail(reason);
    }
}
