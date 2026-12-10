using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

/// <summary>
/// Runs the last function of a burst of calls once the interval has passed since the last call. A call made while an
/// action of the dispatcher runs starts a new cycle, which runs after that action ends; two actions of one dispatcher
/// never overlap, and a function always runs on the thread pool, never inside a caller's call.
/// </summary>
/// <typeparam name="T">The result type of the debounced functions.</typeparam>
public class DebounceDispatcher<T>
{
    private readonly object _locker = new object();

    private readonly TimeSpan _interval;

    private readonly TimeProvider _timeProvider;

    private Cycle? _pending;

    private TaskCompletionSource? _running;

    private long _calls;

    /// <summary>
    /// Creates a dispatcher that waits <paramref name="interval"/> milliseconds after the last call of a burst.
    /// </summary>
    public DebounceDispatcher(int interval)
        : this(interval, TimeProvider.System) { }

    internal DebounceDispatcher(int interval, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _interval = TimeSpan.FromMilliseconds(interval);
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Makes <paramref name="function"/> the function of the pending cycle and restarts its interval. Every caller of
    /// one cycle gets that cycle's result: the result of the last function, run once the interval has passed since the
    /// last call and no earlier action of this dispatcher is running.
    /// </summary>
    /// <remarks>
    /// A call with a token that is already cancelled is refused at once and changes nothing. Cancelling the token of
    /// the latest call ends the pending cycle for every one of its callers; cancelling the token of a call that a later
    /// call replaced cancels only that caller's task. A function that has started runs to its end whatever token is
    /// cancelled.
    /// </remarks>
    public Task<T> DebounceAsync(Func<Task<T>> function, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        Cycle cycle;
        long call;
        bool start = false;
        CancellationTokenRegistration replaced = default;
        lock (_locker)
        {
            call = ++_calls;
            if (_pending is null)
            {
                _pending = cycle = new Cycle();
                start = true;
            }
            else
            {
                cycle = _pending;
                replaced = cycle.Registration;
                cycle.Registration = default;
            }

            cycle.Function = function;
            cycle.Call = call;
            cycle.Timestamp = _timeProvider.GetTimestamp();
        }

        if (start)
        {
            _ = Task.Run(() => WaitAndRunAsync(cycle), CancellationToken.None);
        }

        replaced.Dispose();
        if (!cancellationToken.CanBeCanceled)
        {
            return cycle.Completion.Task;
        }

        var registration = cancellationToken.Register(() => CancelPending(cycle, call, cancellationToken));
        bool stored;
        lock (_locker)
        {
            stored = _pending == cycle && cycle.Call == call;
            if (stored)
            {
                cycle.Registration = registration;
            }
        }

        if (!stored)
        {
            registration.Dispose();
        }

        if (cancellationToken.IsCancellationRequested)
        {
            CancelPending(cycle, call, cancellationToken);
        }

        return cycle.Completion.Task.WaitAsync(cancellationToken);
    }

    private async Task WaitAndRunAsync(Cycle cycle)
    {
        Func<Task<T>> function;
        CancellationTokenRegistration registration;
        TaskCompletionSource ended;
        while (true)
        {
            TimeSpan left;
            Task? running;
            lock (_locker)
            {
                if (_pending != cycle)
                {
                    return;
                }

                left = _interval - _timeProvider.GetElapsedTime(cycle.Timestamp);
                running = _running?.Task;
                if (left <= TimeSpan.Zero && running is null)
                {
                    function = cycle.Function!;
                    registration = cycle.Registration;
                    cycle.Registration = default;
                    _pending = null;
                    _running = ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    break;
                }
            }

            if (left > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(left, _timeProvider, cycle.DelayToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            else
            {
                await running!.ConfigureAwait(false);
            }
        }

        try
        {
            registration.Dispose();
            cycle.DelaySource.Dispose();
            var run = Task.Run(function);
            await ((Task)run).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (run.IsCompletedSuccessfully)
            {
                cycle.Completion.TrySetResult(run.Result);
            }
            else if (run.IsCanceled)
            {
                cycle.Completion.TrySetCanceled();
            }
            else
            {
                cycle.Completion.TrySetException(run.Exception!.InnerExceptions);
            }
        }
        finally
        {
            lock (_locker)
            {
                _running = null;
            }

            ended.TrySetResult();
        }
    }

    private void CancelPending(Cycle cycle, long call, CancellationToken cancellationToken)
    {
        lock (_locker)
        {
            if (_pending != cycle || cycle.Call != call)
            {
                return;
            }

            _pending = null;
        }

        cycle.DelaySource.Cancel();
        cycle.DelaySource.Dispose();
        cycle.Completion.TrySetCanceled(cancellationToken);
    }

    private sealed class Cycle
    {
        public Cycle()
        {
            DelayToken = DelaySource.Token;
            _ = Completion.Task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenSource DelaySource { get; } = new();

        public CancellationToken DelayToken { get; }

        public Func<Task<T>>? Function { get; set; }

        public long Call { get; set; }

        public long Timestamp { get; set; }

        public CancellationTokenRegistration Registration { get; set; }
    }
}

/// <summary>
/// A <see cref="DebounceDispatcher{T}"/> for functions and actions without a result.
/// </summary>
public class DebounceDispatcher : DebounceDispatcher<bool>
{
    /// <summary>
    /// Creates a dispatcher that waits <paramref name="interval"/> milliseconds after the last call of a burst.
    /// </summary>
    public DebounceDispatcher(int interval)
        : base(interval) { }

    internal DebounceDispatcher(int interval, TimeProvider timeProvider)
        : base(interval, timeProvider) { }

    /// <summary>
    /// Debounces <paramref name="function"/> as <see cref="DebounceDispatcher{T}.DebounceAsync"/> does, with the same
    /// token rules; the returned task completes when the cycle's last function has run.
    /// </summary>
    public Task DebounceAsync(Func<Task> function, CancellationToken cancellationToken = default(CancellationToken))
    {
        return DebounceAsync(
            async delegate
            {
                await function();
                return true;
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Debounces <paramref name="action"/>, run on the thread pool, without returning a task; a failure of the action
    /// is written to the debug output. Unlike a function passed to <see cref="DebounceDispatcher{T}.DebounceAsync"/>,
    /// the action is skipped when <paramref name="cancellationToken"/> is cancelled after its cycle has started but
    /// before the thread pool runs it.
    /// </summary>
    public void Debounce(Action action, CancellationToken cancellationToken = default(CancellationToken))
    {
        Task<bool> function() =>
            Task.Run(
                delegate
                {
                    action();
                    return true;
                },
                cancellationToken
            );
        DebounceAsync((Func<Task<bool>>)function, cancellationToken)
            .ContinueWith(
                t => System.Diagnostics.Debug.WriteLine($"Debounce action failed: {t.Exception?.GetBaseException()}"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );
    }
}
