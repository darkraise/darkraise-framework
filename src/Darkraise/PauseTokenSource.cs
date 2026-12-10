namespace Darkraise;

public class PauseTokenSource
{
    internal static readonly Task CompletedTask = Task.CompletedTask;

    private readonly object locker = new();

    private bool paused;

    private SynchronizationContext? pauseResponseContext;
    private TaskCompletionSource<bool>? pauseResponseTcs;

    private readonly List<ResumeWaiter> resumeWaiters = new();

    public PauseToken Token => new(this);

    public bool IsPaused
    {
        get
        {
            lock (locker)
            {
                return paused;
            }
        }
    }

    /// <summary>
    /// Ends the pause: completes the task of <see cref="PauseAsync"/> if no worker has reached a wait yet, and releases
    /// every worker waiting for the resume. A <see cref="PauseAsync"/> after it starts a new pause with a new task.
    /// </summary>
    public void Resume()
    {
        ResumeWaiter[] waiters;
        TaskCompletionSource<bool>? ackTcs;
        SynchronizationContext? ackContext;

        lock (locker)
        {
            if (!paused)
            {
                return;
            }

            paused = false;
            waiters = [.. resumeWaiters];
            resumeWaiters.Clear();

            ackTcs = pauseResponseTcs;
            ackContext = pauseResponseContext;
            pauseResponseTcs = null;
            pauseResponseContext = null;
        }

        if (ackTcs != null)
        {
            Reply(() => ackTcs.TrySetResult(true), ackContext!);
        }

        foreach (var waiter in waiters)
        {
            waiter.Registration.Dispose();
            Reply(() => waiter.Tcs.TrySetResult(true), waiter.Context!);
        }
    }

    /// <summary>
    /// Pauses the source. The returned task completes when a worker reaches a wait for the resume or the source is
    /// resumed, whichever is first. While the source stays paused, a later call returns that same task until a worker has
    /// reached a wait, and an already completed task after that.
    /// </summary>
    public Task PauseAsync()
    {
        lock (locker)
        {
            if (!paused)
            {
                paused = true;
                pauseResponseContext = SynchronizationContext.Current;
                pauseResponseTcs = new TaskCompletionSource<bool>();
            }

            return pauseResponseTcs?.Task ?? CompletedTask;
        }
    }

    // wait while paused
    internal Task WaitForResumeAsync() => WaitForResumeAsync(CancellationToken.None);

    internal Task WaitForResumeAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        TaskCompletionSource<bool>? ackTcs = null;
        SynchronizationContext? ackContext = null;

        ResumeWaiter waiter;

        lock (locker)
        {
            if (!paused)
            {
                return CompletedTask;
            }

            waiter = new ResumeWaiter(SynchronizationContext.Current);
            resumeWaiters.Add(waiter);

            ackTcs = pauseResponseTcs;
            ackContext = pauseResponseContext;

            pauseResponseTcs = null;
            pauseResponseContext = null;
        }

        if (ackTcs != null)
        {
            Reply(() => ackTcs.TrySetResult(true), ackContext!);
        }

        if (cancellationToken.CanBeCanceled)
        {
            var registration = cancellationToken.Register(() => CancelWaiter(waiter, cancellationToken));
            bool stored;
            lock (locker)
            {
                stored = resumeWaiters.Contains(waiter);
                if (stored)
                {
                    waiter.Registration = registration;
                }
            }

            if (!stored)
            {
                registration.Dispose();
            }

            if (cancellationToken.IsCancellationRequested)
            {
                CancelWaiter(waiter, cancellationToken);
            }
        }

        return waiter.Tcs.Task;
    }

    private void CancelWaiter(ResumeWaiter waiter, CancellationToken cancellationToken)
    {
        lock (locker)
        {
            if (!resumeWaiters.Remove(waiter))
            {
                return;
            }
        }

        Reply(() => waiter.Tcs.TrySetCanceled(cancellationToken), waiter.Context!);
    }

    private sealed class ResumeWaiter(SynchronizationContext? context)
    {
        public TaskCompletionSource<bool> Tcs { get; } = new();

        public SynchronizationContext? Context { get; } = context;

        public CancellationTokenRegistration Registration { get; set; }
    }

    // reply helper
    private static void Reply(Action action, SynchronizationContext context)
    {
        // avoid deadlocks
        if (context == null)
        {
            ThreadPool.QueueUserWorkItem(
                (a) =>
                {
                    if (a != null)
                    {
                        ((Action)a)();
                    }
                },
                action
            );
        }
        else
        {
            context.Post(
                (a) =>
                {
                    if (a != null)
                    {
                        ((Action)a)();
                    }
                },
                action
            );
        }
    }
}
