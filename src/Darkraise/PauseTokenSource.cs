namespace Darkraise;

public class PauseTokenSource
{
    internal static readonly Task CompletedTask = Task.CompletedTask;

    private readonly object locker = new();

    private bool paused;

    private SynchronizationContext? pauseResponseContext;
    private TaskCompletionSource<bool>? pauseResponseTcs;

    private readonly Queue<ResumeWaiter> resumeWaiters = new();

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

    // resume
    public void Resume()
    {
        ResumeWaiter[] waiters;

        lock (locker)
        {
            if (!paused)
            {
                return;
            }

            paused = false;
            waiters = [.. resumeWaiters];
            resumeWaiters.Clear();
        }

        foreach (var waiter in waiters)
        {
            Reply(() => waiter.Tcs.TrySetResult(true), waiter.Context!);
        }
    }

    // pause with feedback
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
    internal Task WaitForResumeAsync()
    {
        TaskCompletionSource<bool>? ackTcs = null;
        SynchronizationContext? ackContext = null;

        Task resumeTask;

        lock (locker)
        {
            if (!paused)
            {
                return CompletedTask;
            }

            var waiter = new ResumeWaiter(new TaskCompletionSource<bool>(), SynchronizationContext.Current);
            resumeWaiters.Enqueue(waiter);
            resumeTask = waiter.Tcs.Task;

            ackTcs = pauseResponseTcs;
            ackContext = pauseResponseContext;

            pauseResponseTcs = null;
            pauseResponseContext = null;
        }

        if (ackTcs != null)
        {
            Reply(() => ackTcs.TrySetResult(true), ackContext!);
        }

        return resumeTask;
    }

    private readonly record struct ResumeWaiter(TaskCompletionSource<bool> Tcs, SynchronizationContext? Context);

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
